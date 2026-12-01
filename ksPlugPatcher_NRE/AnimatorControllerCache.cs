using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ksPlugPatcher_NRE
{
    /// <summary>
    /// Hシーンの間、ChaControl.LoadAnimation で読んだモーションのコントローラーを覚えて使い回す（0.14.0）。
    ///
    /// 【原因】
    ///   ksPlug の招待キャラの AI は、待機中に自分でモーション（ダンス・ストレッチ・座るなど）を変える（ksPlug の既定の動き）。
    ///   そのたびに AIGuest.ApplyAnimClip → Animations.LoadAnim → ゲームの ChaControl.LoadAnimation が呼ばれる。
    ///   LoadAnimation は CommonLib.LoadAsset でコントローラーを読み、すぐに AssetBundleManager.UnloadAssetBundle(isUnloadForceRefCount: true) でバンドルを閉じる
    ///   （読んだ物は残す）。そのため同じモーションでも読むたびに、コントローラーとクリップ（cf_adv_00_00 なら約75個、約28MB）の新しいコピーができ、前のコピーは使われなくなる。
    ///   使われなくなったコピーは次の UnloadUnusedAssets まで残るが、H の間はゲームの着替えの後の掃除が止まっていて（HOutfitCleanup の説明）、
    ///   IllusionFixes も RAM の使用率が 75% 未満なら掃除を飛ばすので、着替えるか H を出るまで溜まり続ける（女7・招待6で約600MB/分）。
    ///   招待キャラの自動のモーションを止めると増えない（11分で ±2MB）。
    ///
    /// 【処理】
    ///   H の間だけ、LoadAnimation に Prefix を当て、(マニフェスト, バンドル, アセット名) ごとに最初に読んだコントローラーを覚える。
    ///   2回目からは覚えた物を animBody に入れて返し、読み込みとバンドルの開け閉めを飛ばす（バンドルが開いたままなら Unity が返すのと同じ物なので、動きは変わらない）。
    ///   覚えた物は H を出たとき（と設定を切ったとき）に忘れる。覚えた分（種類ごとに 1つ）は H の間残る。
    ///
    /// 【0.14.1: ksPlug が CommonLib.LoadAsset で直接読む経路】
    ///   主の女性のダンスなどの上書き（HSession.MainActionOver.ReplaceAnim → Character.Animations.LoadAnimator と T_Stand_Carress_1 の基本のコントローラー、DestroyOverride）と、
    ///   Animations.LoadAnim の上書きのモーションの後半は LoadAnimation を通らない。KK の kPlug の同じ経路（MainActionOver）では、ダンスを1回変えるたびに約55MB 残った
    ///   （kPlugPatcher_InviteChrID v1.24.1 で対策）。ksPlug・ksPlugVR にも同じ経路がある。
    ///   これらのメソッドの中の CommonLib.LoadAsset&lt;RuntimeAnimatorController&gt;(string, string, bool, string, bool) の呼び出しを、Transpiler で LoadControllerShared に差し替える
    ///   （命令の operand だけを書き換える。Clone はしない）。LoadControllerShared は H の間だけ上と同じ表で使い回し、それ以外は元の関数を呼ぶ。
    ///   後に続く AssetBundleManager.UnloadAssetBundle は、使い回したときはバンドルが読まれていないので何もしない。毎回作られる AnimatorOverrideController は対象外。
    /// </summary>
    internal static class AnimatorControllerCache
    {
        private const string Tag = "[AnimatorControllerCache]";

        internal static ConfigEntry<bool> Enabled;

        private static readonly Dictionary<string, RuntimeAnimatorController> Cache = new Dictionary<string, RuntimeAnimatorController>();
        private static int _hits, _loads;
        private static bool _failed;
        private static float _nextCheck, _nextSummary;
        private static bool _served;   // Prefix で覚えた物を返した（Postfix で覚え直さない）
        private static int _replaced;

        internal static void BindConfig(ConfigFile config)
        {
            Enabled = config.Bind(
                "AnimatorControllerCache", "EnableInH", true,
                "Hシーンの間、キャラのモーションのコントローラー（ChaControl.LoadAnimation で読む物）を種類ごとに覚えて使い回します（0.14.0）。" +
                "ksPlug の招待キャラが自分でモーションを変えるたびに同じコントローラーの新しいコピー（1回 約28MB）ができ、H を出るか着替えるまで溜まり続ける（約600MB/分）のを防ぎます。" +
                "覚えた分は H を出たときに忘れます。ゲーム中に切り替えられます（切ると、その時点で忘れます）。");
            Enabled.SettingChanged += (s, e) => { if (!Enabled.Value) Forget("設定を切った"); };
        }

        internal static void TryApply(Harmony harmony)
        {
            try
            {
                MethodInfo load = AccessTools.Method(typeof(ChaControl), "LoadAnimation", new[] { typeof(string), typeof(string), typeof(string) });
                if (load == null || load.ReturnType != typeof(RuntimeAnimatorController))
                {
                    PatcherPlugin.Logger.LogWarning($"{Tag} ChaControl.LoadAnimation(string, string, string) が見つからないため適用しません。");
                    return;
                }
                harmony.Patch(load,
                    prefix: new HarmonyMethod(typeof(AnimatorControllerCache), nameof(LoadAnimationPrefix)),
                    postfix: new HarmonyMethod(typeof(AnimatorControllerCache), nameof(LoadAnimationPostfix)));
                PatcherPlugin.Logger.LogInfo($"{Tag} ChaControl.LoadAnimation に適用しました（有効={Enabled.Value}、H の間だけ使い回す）。");
            }
            catch (Exception ex)
            {
                _failed = true;
                PatcherPlugin.Logger.LogWarning($"{Tag} 適用に失敗しました。元のまま動きます: {ex}");
            }
        }

        private static bool InHScene()
        {
            return SceneManager.GetSceneByName("H").isLoaded || SceneManager.GetSceneByName("VRHScene").isLoaded;
        }

        private static string Key(string assetBundleName, string assetName, string manifestName)
        {
            return (manifestName ?? "") + "|" + (assetBundleName ?? "") + "|" + (assetName ?? "");
        }

        private static bool Active { get { return !_failed && Enabled.Value && InHScene(); } }

        // 2回目からは覚えた物を入れて、元の処理（読み込み・バンドルを閉じる）を飛ばす
        private static bool LoadAnimationPrefix(ChaControl __instance, string assetBundleName, string assetName, string manifestName, ref RuntimeAnimatorController __result)
        {
            try
            {
                if (!Active) return true;
                Animator anim = __instance.animBody;
                if (anim == null) return true;
                if (!Cache.TryGetValue(Key(assetBundleName, assetName, manifestName), out RuntimeAnimatorController cached)) return true;
                if (cached == null) return true;   // 何かに破棄された（読み直して覚え直す）
                anim.runtimeAnimatorController = cached;
                __result = cached;
                _hits++;
                _served = true;
                return false;
            }
            catch (Exception ex)
            {
                _failed = true;
                PatcherPlugin.Logger.LogWarning($"{Tag} 失敗したので止めます（元の処理で続けます）: {ex}");
                return true;
            }
        }

        // 元の処理で読んだ物を覚える
        private static void LoadAnimationPostfix(string assetBundleName, string assetName, string manifestName, RuntimeAnimatorController __result)
        {
            if (_served) { _served = false; return; }
            if (__result == null) return;
            try
            {
                if (!Active) return;
                Cache[Key(assetBundleName, assetName, manifestName)] = __result;
                _loads++;
            }
            catch (Exception ex)
            {
                _failed = true;
                PatcherPlugin.Logger.LogWarning($"{Tag} 失敗したので止めます（元の処理で続けます）: {ex}");
            }
        }

        // ===================== 0.14.1: ksPlug が CommonLib.LoadAsset で直接読む経路 =====================

        /// <summary>差し替える (型の名前（root の後）, メソッドの名前)。</summary>
        private static readonly string[][] KsPlugTargets =
        {
            new[] { "HSession.MainActionOver", "ReplaceAnim" },
            new[] { "HSession.MainActionOver", "DestroyOverride" },
            new[] { "Character.Animations", "LoadAnimator" },
            new[] { "Character.Animations", "LoadAnim" },
        };

        /// <summary>Start で、動作中のモードの ksPlug のアセンブリに当てる（無ければ何もしない）。</summary>
        internal static void TryApplyKsPlug(Harmony harmony, Assembly asm, string root)
        {
            if (_failed || asm == null) return;
            try
            {
                var transpiler = new HarmonyMethod(AccessTools.Method(typeof(AnimatorControllerCache), nameof(Transpiler)));
                var done = new List<string>();
                var missing = new List<string>();
                foreach (string[] target in KsPlugTargets)
                {
                    Type t = asm.GetType(root + "." + target[0]);
                    var methods = new List<MethodInfo>();
                    if (t != null)
                        foreach (MethodInfo m in t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                            if (m.Name == target[1] && !m.IsAbstract) methods.Add(m);
                    if (methods.Count == 0) { missing.Add(target[0] + "." + target[1]); continue; }
                    foreach (MethodInfo m in methods)
                    {
                        int before = _replaced;
                        harmony.Patch(m, transpiler: transpiler);
                        if (_replaced > before) done.Add($"{target[0]}.{target[1]}（{_replaced - before}か所）");
                    }
                }
                PatcherPlugin.Logger.LogInfo($"{Tag} {root} の CommonLib.LoadAsset<RuntimeAnimatorController> の呼び出しを差し替えました: {(done.Count == 0 ? "なし" : string.Join("、", done.ToArray()))}" +
                                             (missing.Count > 0 ? $"（見つからない: {string.Join("、", missing.ToArray())}）" : "") + "。");
            }
            catch (Exception ex)
            {
                PatcherPlugin.Logger.LogWarning($"{Tag} {root} の経路の適用に失敗しました（LoadAnimation の使い回しは続けます）: {ex}");
            }
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo shared = AccessTools.Method(typeof(AnimatorControllerCache), nameof(LoadControllerShared));
            foreach (CodeInstruction code in instructions)
            {
                if ((code.opcode == OpCodes.Call || code.opcode == OpCodes.Callvirt) && code.operand is MethodInfo mi && IsLoadController(mi))
                {
                    code.opcode = OpCodes.Call;
                    code.operand = shared;   // ラベルとブロックはそのまま（Clone しない）
                    _replaced++;
                }
                yield return code;
            }
        }

        private static bool IsLoadController(MethodInfo mi)
        {
            if (mi.Name != "LoadAsset" || !mi.IsGenericMethod || mi.DeclaringType != typeof(CommonLib)) return false;
            Type[] args = mi.GetGenericArguments();
            if (args.Length != 1 || args[0] != typeof(RuntimeAnimatorController)) return false;
            ParameterInfo[] ps = mi.GetParameters();
            return ps.Length == 5 && ps[0].ParameterType == typeof(string) && ps[1].ParameterType == typeof(string)
                && ps[2].ParameterType == typeof(bool) && ps[3].ParameterType == typeof(string) && ps[4].ParameterType == typeof(bool);
        }

        /// <summary>CommonLib.LoadAsset&lt;RuntimeAnimatorController&gt;（KKS）と同じ引数。H の間は LoadAnimation と同じ表で使い回す。</summary>
        internal static RuntimeAnimatorController LoadControllerShared(string assetBundleName, string assetName, bool clone, string manifestName, bool check)
        {
            bool active;
            try { active = !clone && Active; }
            catch { active = false; }
            if (!active) return CommonLib.LoadAsset<RuntimeAnimatorController>(assetBundleName, assetName, clone, manifestName, check);
            string key = Key(assetBundleName, assetName, manifestName);
            if (Cache.TryGetValue(key, out RuntimeAnimatorController cached) && cached != null)
            {
                _hits++;
                return cached;
            }
            RuntimeAnimatorController loaded = CommonLib.LoadAsset<RuntimeAnimatorController>(assetBundleName, assetName, clone, manifestName, check);
            if (loaded != null)
            {
                Cache[key] = loaded;
                _loads++;
            }
            return loaded;
        }

        /// <summary>PatcherPlugin.Update から毎フレーム呼ぶ（1秒に1回、H を出たかを見る）。</summary>
        internal static void OnUpdate()
        {
            if (Cache.Count == 0 && _hits == 0) return;
            if (Time.unscaledTime < _nextCheck) return;
            _nextCheck = Time.unscaledTime + 1f;
            if (!InHScene()) { Forget("Hシーンを出た"); return; }
            // 確かめるための記録（5分に1回、使い回したときだけ）
            if (_hits > 0 && Time.unscaledTime >= _nextSummary)
            {
                if (_nextSummary > 0f)
                    PatcherPlugin.Logger.LogInfo($"{Tag} H の間: 覚えたコントローラー {Cache.Count}種・読んだ {_loads}回・使い回した {_hits}回。");
                _nextSummary = Time.unscaledTime + 300f;
            }
        }

        private static void Forget(string reason)
        {
            if (Cache.Count == 0 && _hits == 0 && _loads == 0) return;
            PatcherPlugin.Logger.LogInfo($"{Tag} {reason}ので、覚えたコントローラー {Cache.Count}種を忘れます（この H で読んだ {_loads}回・使い回した {_hits}回）。");
            Cache.Clear();
            _hits = _loads = 0;
            _nextSummary = 0f;
        }
    }
}
