using System;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace ksPlugPatcher_NRE
{
    internal static class InviteMenuGuiCache
    {
        internal static ConfigEntry<bool> CacheCardButtonStyle;
        private static Func<bool> _inProcess;
        private static Func<Texture2D> _normal, _hover, _active;
        private static GUISkin _skin;
        private static readonly GUIStyle[] Styles = new GUIStyle[2];
        private static bool _ready;

        internal static void BindConfig(ConfigFile config)
        {
            CacheCardButtonStyle = config.Bind("InviteMenuGUI", "CacheCardButtonStyle", true,
                "通常版のみ。招待メニューのカードの GUIStyle を通常・招待処理中ごとに使い回します。ゲーム中に切り替え可。");
            CacheCardButtonStyle.SettingChanged += (s, e) => Clear();
        }

        internal static void TryApply(Harmony harmony, Assembly asm, string root)
        {
            if (root != "ksPlug") return;
            try
            {
                Type menu = asm.GetType(root + ".Menu.MenuInvite");
                Type core = asm.GetType(root + ".Core");
                Type textures = asm.GetType(root + ".Menu.UItexture");
                MethodInfo method = menu == null ? null : AccessTools.DeclaredMethod(menu, "CardButtonStyle",
                    new[] { typeof(GUIContent).MakeByRefType(), typeof(Texture), typeof(string) });
                FieldInfo dealer = core == null ? null : AccessTools.Field(core, "dealer");
                MethodInfo inProcess = dealer == null ? null : AccessTools.PropertyGetter(dealer.FieldType, "InProcess");
                if (method == null || method.IsStatic || method.ReturnType != typeof(GUIStyle) || dealer == null || !dealer.IsStatic
                    || inProcess == null || inProcess.IsStatic || inProcess.ReturnType != typeof(bool) || inProcess.GetParameters().Length != 0)
                    throw new InvalidOperationException("MenuInvite.CardButtonStyle / Core.dealer.InProcess が想定の形ではありません。");
                _normal = ResolveTexture(textures, "GetOverBG_grad_whiteBorder");
                _hover = ResolveTexture(textures, "GetOverBG_highlight");
                _active = ResolveTexture(textures, "GetOverBG_active");
                var dm = new DynamicMethod("InviteMenuGUI_InProcess", typeof(bool), Type.EmptyTypes, typeof(InviteMenuGuiCache), true);
                ILGenerator il = dm.GetILGenerator();
                il.Emit(OpCodes.Ldsfld, dealer);
                il.Emit(OpCodes.Callvirt, inProcess);
                il.Emit(OpCodes.Ret);
                _inProcess = (Func<bool>)dm.CreateDelegate(typeof(Func<bool>));
                harmony.Patch(method, prefix: new HarmonyMethod(AccessTools.Method(typeof(InviteMenuGuiCache), nameof(Prefix))));
                _ready = true;
                PatcherPlugin.Logger.LogInfo($"[InviteMenuGUI] CardButtonStyle に適用しました（有効={CacheCardButtonStyle.Value}、ゲーム中に切り替え可）。");
            }
            catch (Exception ex)
            {
                PatcherPlugin.Logger.LogWarning($"[InviteMenuGUI] 適用できないため元の処理を使います: {ex.Message}");
            }
        }

        private static Func<Texture2D> ResolveTexture(Type type, string name)
        {
            MethodInfo method = type == null ? null : AccessTools.DeclaredMethod(type, name, Type.EmptyTypes);
            if (method == null || !method.IsStatic || method.ReturnType != typeof(Texture2D))
                throw new InvalidOperationException(name + " が想定の形ではありません。");
            return (Func<Texture2D>)Delegate.CreateDelegate(typeof(Func<Texture2D>), method);
        }

        // 引数番号を使い、対象側の引数名には依存しない。
        private static bool Prefix(ref GUIContent __0, Texture __1, string __2, ref GUIStyle __result)
        {
            if (!_ready || !CacheCardButtonStyle.Value || PatcherPlugin.IsQuitting) return true;
            try
            {
                GUISkin skin = GUI.skin;
                if (_skin != skin) { Clear(); _skin = skin; }
                bool busy = _inProcess();
                int index = busy ? 1 : 0;
                GUIStyle style = Styles[index];
                if (style == null || style.normal.background == null || style.hover.background == null || style.active.background == null)
                {
                    Texture2D normal = _normal();
                    style = new GUIStyle(skin.button);
                    style.normal.background = normal;
                    style.hover.background = busy ? normal : _hover();
                    style.active.background = busy ? normal : _active();
                    Styles[index] = style;
                }
                __0.image = __1;
                __0.tooltip = __2;
                __result = style;
                return false;
            }
            catch (Exception ex)
            {
                CacheCardButtonStyle.Value = false;
                Clear();
                PatcherPlugin.Logger.LogError($"[InviteMenuGUI] CacheCardButtonStyle を false にして元の処理に戻します: {ex}");
                return true;
            }
        }

        private static void Clear() { _skin = null; Styles[0] = Styles[1] = null; }
    }
}
