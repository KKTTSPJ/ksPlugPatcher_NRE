using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ksPlugPatcher_NRE
{
    // 通常版の HItem の有無と招待キャラのキス判定を、登録された対象から調べる。
    internal static class KsPlugSearchCache
    {
        internal static ConfigEntry<bool> CacheHItemCheck, CacheGuestKissCheck;
        internal static ConfigEntry<int> VerifyIntervalFrames;
        private static readonly Targets Items = new Targets("HItem");
        private static readonly Targets Guests = new Targets("AIGuest");
        private static Func<Component, bool> _inKiss;
        private static bool _itemsReady, _guestsReady;
        private static int _mismatchLogs;

        internal static void BindConfig(ConfigFile config)
        {
            CacheHItemCheck = config.Bind("KsPlugSearchCache", "CacheHItemCheck", true,
                "通常版のみ。H のアイテムが無いときの毎フレームの全体検索を省きます。アイテムがあるときのクリック判定は元の処理を使います。ゲーム中に切り替え可。");
            CacheGuestKissCheck = config.Bind("KsPlugSearchCache", "CacheGuestKissCheck", true,
                "通常版のみ。招待キャラのキス判定を登録した対象から調べ、毎フレームの全体検索を省きます。ゲーム中に切り替え可。");
            VerifyIntervalFrames = config.Bind("KsPlugSearchCache", "VerifyIntervalFrames", 300,
                new ConfigDescription("元の全体検索で照合する間隔。0 は初回・シーン読み込み後・設定変更後だけ。食い違えば警告を出して覚え直します。",
                    new AcceptableValueRange<int>(0, 100000)));
            CacheHItemCheck.SettingChanged += (s, e) => Items.NeedFull = true;
            CacheGuestKissCheck.SettingChanged += (s, e) => Guests.NeedFull = true;
            VerifyIntervalFrames.SettingChanged += (s, e) => { Items.NeedFull = Guests.NeedFull = true; };
        }

        internal static void TryApply(Harmony harmony, Assembly asm, string root)
        {
            if (root != "ksPlug") return;
            ApplyOne(harmony, asm.GetType(root + ".HSession.HItem"), Items,
                "SearchItemUnderCursor", nameof(ItemStartPostfix), nameof(ItemPrefix), false);
            ApplyOne(harmony, asm.GetType(root + ".Character.AIGuest"), Guests,
                "AreGuestInKiss", nameof(GuestStartPostfix), nameof(GuestPrefix), true);
            if (_itemsReady || _guestsReady) SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void ApplyOne(Harmony harmony, Type type, Targets targets, string methodName,
            string startHook, string prefix, bool guest)
        {
            try
            {
                MethodInfo method = type == null ? null : AccessTools.DeclaredMethod(type, methodName, Type.EmptyTypes);
                MethodInfo start = type == null ? null : AccessTools.DeclaredMethod(type, "Start", Type.EmptyTypes);
                MethodInfo getter = guest && type != null ? AccessTools.PropertyGetter(type, "InKiss") : null;
                if (type == null || !typeof(Component).IsAssignableFrom(type) || method == null || !method.IsStatic
                    || method.ReturnType != (guest ? typeof(bool) : type) || start == null || start.IsStatic || start.ReturnType != typeof(void)
                    || (guest && (getter == null || getter.IsStatic || getter.ReturnType != typeof(bool) || getter.GetParameters().Length != 0)))
                {
                    PatcherPlugin.Logger.LogWarning($"[SearchCache] {targets.Name} の型・メソッドが想定の形でないため適用しません。");
                    return;
                }
                targets.Type = type;
                if (guest)
                {
                    var dm = new DynamicMethod("KsPlugSearchCache_InKiss", typeof(bool), new[] { typeof(Component) }, typeof(KsPlugSearchCache), true);
                    ILGenerator il = dm.GetILGenerator();
                    il.Emit(OpCodes.Ldarg_0);
                    il.Emit(OpCodes.Castclass, type);
                    il.Emit(OpCodes.Callvirt, getter);
                    il.Emit(OpCodes.Ret);
                    _inKiss = (Func<Component, bool>)dm.CreateDelegate(typeof(Func<Component, bool>));
                }
                harmony.Patch(start, postfix: new HarmonyMethod(AccessTools.Method(typeof(KsPlugSearchCache), startHook)));
                harmony.Patch(method, prefix: new HarmonyMethod(AccessTools.Method(typeof(KsPlugSearchCache), prefix)));
                if (guest) _guestsReady = true; else _itemsReady = true;
                PatcherPlugin.Logger.LogInfo($"[SearchCache] {targets.Name} に適用しました（有効={(guest ? CacheGuestKissCheck.Value : CacheHItemCheck.Value)}、照合={VerifyIntervalFrames.Value} frames）。");
            }
            catch (Exception ex) { Disable(guest, ex); }
        }

        private static void ItemStartPostfix(Component __instance) { Register(Items, __instance, false); }
        private static void GuestStartPostfix(Component __instance) { Register(Guests, __instance, true); }
        private static void Register(Targets targets, Component instance, bool guest)
        {
            try { targets.Remember(instance); }
            catch (Exception ex) { Disable(guest, ex); }
        }

        // 戻り値は元のメソッドの既定値（null）。対象があるときは Raycast を含む元の処理へ進む。
        private static bool ItemPrefix()
        {
            Items.Calls++;
            if (!_itemsReady || !CacheHItemCheck.Value || PatcherPlugin.IsQuitting) { Items.Searches++; return true; }
            try
            {
                bool any = Items.Any(null);
                if (Items.VerifyDue()) any = Items.Verify(null);
                if (any) Items.Searches++;
                return any;
            }
            catch (Exception ex) { Disable(false, ex); Items.Searches++; return true; }
        }

        private static bool GuestPrefix(ref bool __result)
        {
            Guests.Calls++;
            if (!_guestsReady || !CacheGuestKissCheck.Value || PatcherPlugin.IsQuitting) { Guests.Searches++; return true; }
            try
            {
                __result = Guests.VerifyDue() ? Guests.Verify(_inKiss) : Guests.Any(_inKiss);
                return false;
            }
            catch (Exception ex) { Disable(true, ex); Guests.Searches++; return true; }
        }

        private static void Disable(bool guest, Exception ex)
        {
            (guest ? CacheGuestKissCheck : CacheHItemCheck).Value = false;
            PatcherPlugin.Logger.LogError($"[SearchCache] {(guest ? "CacheGuestKissCheck" : "CacheHItemCheck")} を false にして元の処理に戻します: {ex}");
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            PatcherPlugin.Logger.LogInfo($"[SearchCache] 前回のシーン読み込みから: HItem 呼出 {Items.Calls} / 全体検索 {Items.Searches} / 食い違い {Items.Mismatches}; " +
                $"AIGuest 呼出 {Guests.Calls} / 全体検索 {Guests.Searches} / 食い違い {Guests.Mismatches}（次={scene.name}, {mode}）");
            try { Items.ResetScene(); }
            catch (Exception ex) { Disable(false, ex); }
            try { Guests.ResetScene(); }
            catch (Exception ex) { Disable(true, ex); }
        }

        private sealed class Targets
        {
            internal readonly string Name;
            internal Type Type;
            internal bool NeedFull = true;
            internal long Calls, Searches, Mismatches;
            private int _nextVerify;
            private readonly List<Component> _list = new List<Component>();
            private readonly HashSet<object> _set = new HashSet<object>(RefComparer.Instance);
            internal Targets(string name) { Name = name; }
            internal void Remember(Component c)
            {
                if (!ReferenceEquals(c, null) && _set.Add(c)) _list.Add(c);
            }
            internal bool Any(Func<Component, bool> predicate)
            {
                bool found = false;
                for (int i = _list.Count - 1; i >= 0; i--)
                {
                    Component c = _list[i];
                    if (c == null) { _set.Remove(c); _list.RemoveAt(i); continue; }
                    if (!found && c.gameObject.activeInHierarchy && (predicate == null || predicate(c))) found = true;
                }
                return found;
            }
            internal bool VerifyDue()
            {
                int frame = Time.frameCount, interval = VerifyIntervalFrames.Value;
                if (!NeedFull && (interval == 0 || frame < _nextVerify)) return false;
                NeedFull = false;
                _nextVerify = frame + Math.Max(1, interval);
                return true;
            }
            internal bool Verify(Func<Component, bool> predicate)
            {
                Searches++;
                UnityEngine.Object[] all = UnityEngine.Object.FindObjectsOfType(Type);
                var actual = new HashSet<object>(all, RefComparer.Instance);
                bool mismatch = false, result = false;
                foreach (Component c in _list)
                    if (c != null && c.gameObject.activeInHierarchy && !actual.Contains(c)) mismatch = true;
                foreach (UnityEngine.Object obj in all)
                {
                    if (!_set.Contains(obj)) mismatch = true;
                    if (predicate == null || predicate((Component)obj)) result = true;
                }
                // 一覧が同じでもプロパティの読み取り結果を照合する。
                if (Any(predicate) != result) mismatch = true;
                if (mismatch)
                {
                    Mismatches++;
                    if (_mismatchLogs++ < 20)
                        PatcherPlugin.Logger.LogWarning($"[SearchCache] {Name} が元の検索と食い違いました。元の検索={all.Length} 個。覚え直し、この回は元の検索を使います。");
                }
                // 非アクティブの登録は残す（再有効化されたとき Start は再実行されない）。
                for (int i = _list.Count - 1; i >= 0; i--)
                {
                    Component c = _list[i];
                    if (c == null || (c.gameObject.activeInHierarchy && !actual.Contains(c)))
                    { _set.Remove(c); _list.RemoveAt(i); }
                }
                foreach (UnityEngine.Object obj in all) Remember((Component)obj);
                return result;
            }
            internal void ResetScene()
            {
                Calls = Searches = Mismatches = 0;
                NeedFull = true;
                Any(null); // 破棄された参照だけ解放。加算ロードの既存対象は残す。
            }
        }

        private sealed class RefComparer : IEqualityComparer<object>
        {
            internal static readonly RefComparer Instance = new RefComparer();
            public new bool Equals(object x, object y) { return ReferenceEquals(x, y); }
            public int GetHashCode(object obj) { return RuntimeHelpers.GetHashCode(obj); }
        }
    }
}
