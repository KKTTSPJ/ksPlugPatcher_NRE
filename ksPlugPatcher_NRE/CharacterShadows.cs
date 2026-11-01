using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace ksPlugPatcher_NRE
{
    /// <summary>CharacterShadowsVR / CharacterShadowsDesktop の選択肢。</summary>
    internal enum CharacterShadowMode
    {
        /// <summary>元のまま。</summary>
        Keep,
        /// <summary>ksPlug の招待キャラ（AIGuest）の投射影を止める。メインのキャラと男の影は残す。</summary>
        Invited,
        /// <summary>Hシーンの全キャラ（男を含む）の投射影を止める。</summary>
        All,
    }

    /// <summary>
    /// Hシーンの間、キャラの投射影（影を地面や他のキャラに落とす処理）を止める（0.13.0）。
    /// kPlugPatcher_InviteChrID 1.23.0〜1.23.1 の InvitedCharacterShadows を KKS 向けに移したもの。
    ///   KKS では Invited で GPU 約 −4.3ms/f（通常モード・女7、VR・女6）、VR の fps 約 28 → 31。通常モードは CPU が律速で fps は変わらなかった。
    ///   既定は VR・通常モードとも Invited（KK の kPlugPatcher 1.23.1 と同じ）。
    /// 方法（kPlugPatcher と同じ）:
    ///   - 対象を変えるときだけ書き、毎フレームは触らない。1秒に1回、Manager.Character に登録されたキャラから対象を選び直す
    ///     （招待・交代・着替えで増えた Renderer にも1秒以内に当てる）。
    ///   - 通常の Renderer は shadowCastingMode を Off にする。影だけを描く Renderer（ShadowsOnly）は Off にすると本体が見えてしまうので、
    ///     代わりに Renderer.enabled を false にする。元の値を覚えて、対象から外れたとき・設定を Keep にしたとき・Hシーンを出たときに戻す。
    ///   - 自分が書いた値を他の処理が書き換えた Renderer は、取り合わずに手放す（戻すときも上書きしない）。
    ///   - 招待キャラは、ksPlug がキャラに付ける AIGuest がちょうどその型で付いているもの（メインのキャラは AIMain）。
    /// </summary>
    internal static class CharacterShadows
    {
        private const string Tag = "[CharacterShadows]";

        internal static ConfigEntry<CharacterShadowMode> VRMode;
        internal static ConfigEntry<CharacterShadowMode> DesktopMode;

        private sealed class Lease
        {
            internal readonly Renderer Renderer;
            internal readonly ShadowCastingMode OriginalShadow;
            internal readonly bool OriginalEnabled, Hide;
            internal Lease(Renderer renderer)
            {
                Renderer = renderer; OriginalShadow = renderer.shadowCastingMode;
                OriginalEnabled = renderer.enabled; Hide = OriginalShadow == ShadowCastingMode.ShadowsOnly;
            }
            // 自分が変えた方の値だけを持つ。触っていない方の値は戻さない
            internal bool Owned { get { return Hide ? !Renderer.enabled : Renderer.shadowCastingMode == ShadowCastingMode.Off; } }
            internal void Apply()
            {
                if (Hide) Renderer.enabled = false;
                else Renderer.shadowCastingMode = ShadowCastingMode.Off;
            }
            internal void Restore()
            {
                if (Hide) Renderer.enabled = OriginalEnabled;
                else Renderer.shadowCastingMode = OriginalShadow;
            }
        }

        private static readonly Dictionary<Renderer, Lease> Held = new Dictionary<Renderer, Lease>();
        private static readonly HashSet<Renderer> Abandoned = new HashSet<Renderer>();
        private static readonly HashSet<Renderer> Desired = new HashSet<Renderer>();
        private static readonly List<Renderer> Buffer = new List<Renderer>();
        private static readonly bool VRProcess = Paths.ProcessName.EndsWith("VR", StringComparison.OrdinalIgnoreCase);
        private static CharacterShadowMode _applied = CharacterShadowMode.Keep;
        private static Type _guestType;
        private static bool _failed;
        private static float _nextScan;
        private static string _lastSummary;

        internal static void BindConfig(ConfigFile config)
        {
            VRMode = config.Bind(
                "CharacterShadows", "CharacterShadowsVR", CharacterShadowMode.Invited,
                "VR（ksPlugVR）の Hシーンの間、キャラの投射影（影を落とす処理）を止めます（0.13.0）。Keep = 元のまま、Invited = 招待キャラだけ（メインのキャラと男の影は残す）、All = 全キャラ。" +
                "KKS VR・女6で、Invited は GPU 約4.3ms 短くなり、fps が約28から31になりました（All はさらに約0.6ms）。キャラの影が消えます。1秒に1回対象を選び直し、Keep にしたときと Hシーンを出たときは元に戻します。ゲーム中に切り替えられます。");
            DesktopMode = config.Bind(
                "CharacterShadows", "CharacterShadowsDesktop", CharacterShadowMode.Invited,
                "通常モード（ksPlug）の Hシーンで、キャラの投射影を止めます（0.13.0）。選択肢は CharacterShadowsVR と同じ。KKS・女7で、Invited は GPU 約4.3ms 短くなりました（CPU が律速のときは fps は変わりません）。ゲーム中に切り替えられます。");
            VRMode.SettingChanged += (s, e) => _nextScan = 0f;
            DesktopMode.SettingChanged += (s, e) => _nextScan = 0f;
        }

        /// <summary>Start で、動作中のモードの ksPlug のアセンブリから AIGuest を引く（無ければ Invited では何も止めない）。</summary>
        internal static void ResolveTypes(Assembly asm, string root)
        {
            _guestType = asm != null ? asm.GetType(root + ".Character.AIGuest") : null;
            if (_guestType == null)
                PatcherPlugin.Logger.LogWarning($"{Tag} {root}.Character.AIGuest が見つからないため、Invited では何も止めません。");
        }

        /// <summary>PatcherPlugin.Update から毎フレーム呼ぶ（重い処理は1秒に1回と、設定や Hシーンが変わったときだけ）。</summary>
        internal static void Tick()
        {
            if (_failed || VRMode == null) return;
            try
            {
                var mode = VRProcess ? VRMode.Value : DesktopMode.Value;
                if (mode == CharacterShadowMode.Keep && _applied == CharacterShadowMode.Keep) return;
                if (Time.unscaledTime < _nextScan) return;
                _nextScan = Time.unscaledTime + 1f;

                var want = InHScene() ? mode : CharacterShadowMode.Keep;
                if (want != _applied)
                {
                    PatcherPlugin.Logger.LogInfo($"{Tag} {_applied} → {want}（{(VRProcess ? "VR" : "通常モード")}。frame={Time.frameCount}）");
                    _applied = want;
                }
                if (want == CharacterShadowMode.Keep)
                {
                    RestoreAll();
                    Abandoned.Clear();
                    _lastSummary = null;
                    return;
                }
                Reconcile(want);
            }
            catch (Exception ex)
            {
                _failed = true;
                PatcherPlugin.Logger.LogWarning($"{Tag} 失敗したので、元に戻してこの起動の間は止めます: {ex}");
                try { RestoreAll(); } catch { }
            }
        }

        private static bool InHScene()
        {
            return SceneManager.GetSceneByName("H").isLoaded || SceneManager.GetSceneByName("VRHScene").isLoaded;
        }

        private static void Reconcile(CharacterShadowMode want)
        {
            Desired.Clear();
            int characters = 0;
            foreach (var cha in Manager.Character.dictEntryChara.Values)
            {
                if (cha == null || !cha.gameObject.activeInHierarchy || !cha.visibleAll) continue;
                if (want == CharacterShadowMode.Invited && !IsInvited(cha)) continue;
                characters++;
                cha.GetComponentsInChildren(true, Buffer);
                foreach (var r in Buffer)
                    if (r is MeshRenderer || r is SkinnedMeshRenderer) Desired.Add(r);
            }
            Buffer.Clear();

            int released = 0, restored = 0, written = 0;
            foreach (var renderer in Held.Keys.ToList())
            {
                var lease = Held[renderer];
                if (renderer == null) { Held.Remove(renderer); continue; }   // キャラと一緒に破棄された
                if (!lease.Owned) { Held.Remove(renderer); Abandoned.Add(renderer); released++; continue; }
                if (!Desired.Contains(renderer)) { lease.Restore(); Held.Remove(renderer); restored++; }
            }
            foreach (var renderer in Desired)
            {
                if (renderer == null || Abandoned.Contains(renderer) || Held.ContainsKey(renderer) || renderer.shadowCastingMode == ShadowCastingMode.Off) continue;
                var lease = new Lease(renderer);
                if (lease.Hide && !lease.OriginalEnabled) continue;   // 影だけの Renderer が元から止まっている
                Held.Add(renderer, lease);   // 書く前に覚える（途中で失敗しても戻せるように）
                lease.Apply();
                written++;
            }
            Desired.Clear();

            int hidden = Held.Values.Count(l => l.Hide);
            string summary = $"対象のキャラ {characters}人・止めている Renderer {Held.Count}個（うち影だけの Renderer {hidden}個）";
            if (written > 0 || restored > 0 || released > 0 || summary != _lastSummary)
            {
                _lastSummary = summary;
                PatcherPlugin.Logger.LogInfo($"{Tag} {want}: {summary}。今回 止めた {written}・戻した {restored}・他の処理が書き換えたので手放した {released}（frame={Time.frameCount}）");
            }
        }

        private static bool IsInvited(ChaControl cha)
        {
            if (_guestType == null) return false;
            foreach (var mb in cha.GetComponents<MonoBehaviour>())
                if (mb != null && mb.GetType() == _guestType) return true;
            return false;
        }

        private static void RestoreAll()
        {
            if (Held.Count == 0) return;
            int restored = 0, released = 0;
            foreach (var pair in Held.ToList())
            {
                try
                {
                    if (pair.Key == null) continue;
                    if (pair.Value.Owned) { pair.Value.Restore(); restored++; }
                    else released++;
                }
                catch (Exception ex) { PatcherPlugin.Logger.LogWarning($"{Tag} 元に戻せませんでした: {ex.Message}"); }
            }
            Held.Clear();
            PatcherPlugin.Logger.LogInfo($"{Tag} 元に戻しました: Renderer {restored}個（他の処理が書き換えていたので触らなかった {released}個。frame={Time.frameCount}）");
        }
    }
}
