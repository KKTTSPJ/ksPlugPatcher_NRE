using System;
using System.Collections;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;

namespace ksPlugPatcher_NRE
{
    /// <summary>
    /// 主役の H に招待キャラを JOIN させたとき、3 人目以降が 2 人目と同じ位置に重なる問題（0.17.5。未確認）。
    ///
    /// 原因（ksPlug 1.7.6 のコードから）: JOIN できるのは 2 人（主役の女性の 4P の床の奉仕だけ）。
    ///   MultiPAnimModifier.IsMultiIdInNextAnim は番号 1 だけを確かめ、番号 2 以上は無条件に許可する。
    ///   4S の床の奉仕から JOIN の候補を探すと 3S に戻るので、3 人目（番号 2）が番号 0 と同じアニメ・同じ位置（主役の位置）で残り、重なる。
    ///
    /// 対策: すでに 2 人が JOIN しているとき、Core.JoinMainAct を何もしないで戻す。
    ///   IsMultiIdInNextAnim も、番号 2 以上は false にする（体位の切り替えで残らない）。
    /// </summary>
    internal static class MainJoinLimit
    {
        private const string Tag = "[MainJoinLimit]";
        private const int MaxJoin = 2;

        internal static ConfigEntry<bool> LimitMainJoin;

        private static PropertyInfo _linkedProp;
        private static int _blocked;

        internal static void BindConfig(ConfigFile config)
        {
            LimitMainJoin = config.Bind(
                "MainJoin", "LimitMainJoin", true,
                "主役の H に招待キャラを JOIN できるのを 2 人までにします（0.17.5）。ksPlug は 3 人目も許してしまい、2 人目と同じ位置に重なります。" +
                "false にすると ksPlug のままです。ゲーム中に切り替えられます。");
        }

        internal static void TryApply(Harmony harmony, Assembly asm, string root)
        {
            if (asm == null) return;
            try
            {
                Type core = asm.GetType(root + ".Core");
                Type mod = asm.GetType(root + ".HSession.MultiPAnimModifier");
                _linkedProp = core?.GetProperty("LinkedToMain", BindingFlags.Public | BindingFlags.Static);
                MethodInfo join = core?.GetMethod("JoinMainAct", BindingFlags.Public | BindingFlags.Static);
                MethodInfo isId = mod?.GetMethod("IsMultiIdInNextAnim", BindingFlags.Public | BindingFlags.Static);
                if (_linkedProp == null || join == null || isId == null)
                {
                    PatcherPlugin.Logger.LogWarning($"{Tag} ksPlug の型が見つからないため適用しません（LinkedToMain {_linkedProp != null}、JoinMainAct {join != null}、IsMultiIdInNextAnim {isId != null}）。");
                    return;
                }
                harmony.Patch(join, prefix: new HarmonyMethod(typeof(MainJoinLimit), nameof(JoinPrefix)));
                harmony.Patch(isId, postfix: new HarmonyMethod(typeof(MainJoinLimit), nameof(IsIdPostfix)));
                PatcherPlugin.Logger.LogInfo($"{Tag} Core.JoinMainAct と MultiPAnimModifier.IsMultiIdInNextAnim に当てました（JOIN は {MaxJoin} 人まで: {LimitMainJoin.Value}）。");
            }
            catch (Exception ex)
            {
                PatcherPlugin.Logger.LogWarning($"{Tag} 適用できませんでした（ksPlug は元のまま）: {ex.Message}");
            }
        }

        private static bool JoinPrefix()
        {
            try
            {
                if (!LimitMainJoin.Value) return true;
                IList list = _linkedProp.GetValue(null, null) as IList;
                if (list != null && list.Count >= MaxJoin)
                {
                    if (_blocked++ < 5) PatcherPlugin.Logger.LogInfo($"{Tag} すでに {list.Count} 人が JOIN しているため、3 人目以降の JOIN を止めました。");
                    return false;
                }
            }
            catch (Exception)
            {
            }
            return true;
        }

        private static void IsIdPostfix(int mId, ref bool __result)
        {
            try
            {
                if (LimitMainJoin.Value && mId >= MaxJoin) __result = false;
            }
            catch (Exception)
            {
            }
        }
    }
}
