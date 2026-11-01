using System;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace ksPlugPatcher_NRE
{
    /// <summary>
    /// ksPlugVR のキャラメニュー（<c>Menu.MChara</c>）が、着替えで作り直された骨を持ち続けて毎フレーム例外になる問題の回避策（0.12.0、VR のみ）。
    /// kPlugPatcher_InviteChrID 1.23.1 の MChara の回避策を ksPlugVR 向けに移したもの。
    ///
    /// 【不具合の仕組み】
    ///   MChara.Start が背骨のボーン（<c>Ai.ChaCore.BoneCtrl.Spine.spine3.trs</c>）を <c>refTrs</c> に覚え、LateUpdate が毎フレームその位置を読む（null を確かめない）。
    ///   メニューを開いたまま衣装メニューから着替えると、体が作り直されて refTrs が破棄済みになる（CtrlBonesStaleRefFix が CtrlBones を探し直しても、MChara の写しは古いまま）。
    ///   例外はメニューを消す処理（ShowMenu が false なら RootObj を破棄）より前で起きるので、メニューは H を出るまで閉じられない。
    ///   ksPlugVR 1.7.3 で、骨を足すカード（Mod Bone Implantor）を着替えるたびに再現し、H を出るまで 5,087 件出た（docs/KSPLUG_ISSUES.md #17）。
    ///
    /// 【回避策】
    ///   MChara.LateUpdate の前で、refTrs が破棄されていれば今の spine3.trs に覚え直す。spine3 もまだ破棄されたまま（CtrlBones の探し直しがこのフレームの後）なら、
    ///   そのフレームはメニューの更新を休む。上限のフレーム数を過ぎても戻らなければ、キャラの根元に付けてメニューを閉じられるようにする。キャラごと無いときは元の処理に任せる。
    /// </summary>
    internal static class VRCharaMenuStaleRefFix
    {
        private const string Tag = "[ksPlugStaleRefFix][MChara]";

        /// <summary>CtrlBones の探し直しを待つ上限のフレーム数。過ぎたらキャラの根元に付ける。</summary>
        private const int FallbackFrames = 300;

        internal static ConfigEntry<bool> Enabled;

        private static FieldInfo _refTrs, _spine3, _trs;
        private static MethodInfo _ai, _chaCore, _boneCtrl, _spine, _cha;
        private static int _skipped;

        internal static void BindConfig(ConfigFile config)
        {
            Enabled = config.Bind("KsPlugStaleRefFix", "EnableVRCharaMenuStaleRefFix", true,
                "VR のみ（0.12.0）。ksPlugVR のキャラメニューを開いたまま着替えると、メニューが作り直される前の背骨を持ち続け、毎フレーム例外が出て H を出るまで閉じられなくなる問題の回避策。" +
                "背骨が破棄されていれば今の背骨に覚え直します。ゲーム中に切り替え可。");
        }

        internal static void TryApply(Harmony harmony, Assembly asm, string root)
        {
            if (root != "ksPlugVR") return;
            try
            {
                Type menu = asm.GetType("ksPlugVR.Menu.MChara");
                Type ai = asm.GetType("ksPlugVR.Character.AI");
                Type chaCore = asm.GetType("ksPlugVR.Character.ChaCore");
                Type bones = asm.GetType("ksPlugVR.Character.CtrlBones");
                Type spineDef = bones == null ? null : bones.GetNestedType("SpineDef", BindingFlags.Public | BindingFlags.NonPublic);
                Type offsets = bones == null ? null : bones.GetNestedType("Offsets", BindingFlags.Public | BindingFlags.NonPublic);
                if (menu == null || ai == null || chaCore == null || bones == null || spineDef == null || offsets == null)
                {
                    PatcherPlugin.Logger.LogInfo($"{Tag} この ksPlugVR には MChara / CtrlBones が見つからないため、適用しません。");
                    return;
                }
                _refTrs = AccessTools.Field(menu, "refTrs");
                _ai = AccessTools.PropertyGetter(menu, "Ai");
                _chaCore = AccessTools.PropertyGetter(ai, "ChaCore");
                _boneCtrl = AccessTools.PropertyGetter(chaCore, "BoneCtrl");
                _spine = AccessTools.PropertyGetter(bones, "Spine");
                _cha = AccessTools.PropertyGetter(ai, "Cha");
                _spine3 = AccessTools.Field(spineDef, "spine3");
                _trs = AccessTools.Field(offsets, "trs");
                MethodInfo lateUpdate = AccessTools.DeclaredMethod(menu, "LateUpdate");
                if (_refTrs == null || _refTrs.FieldType != typeof(Transform) || _ai == null || _ai.ReturnType != ai
                    || _chaCore == null || _chaCore.ReturnType != chaCore || _boneCtrl == null || _boneCtrl.ReturnType != bones
                    || _spine == null || _spine.ReturnType != spineDef || _spine3 == null || _spine3.FieldType != offsets
                    || _trs == null || _trs.FieldType != typeof(Transform) || _cha == null || _cha.ReturnType != typeof(ChaControl) || lateUpdate == null)
                {
                    PatcherPlugin.Logger.LogWarning($"{Tag} MChara.refTrs / Ai.ChaCore.BoneCtrl.Spine.spine3.trs が想定の形でないため、適用しません。");
                    return;
                }
                harmony.Patch(lateUpdate, prefix: new HarmonyMethod(AccessTools.Method(typeof(VRCharaMenuStaleRefFix), nameof(Prefix))) { priority = Priority.Last });
                PatcherPlugin.Logger.LogInfo($"{Tag} ksPlugVR.Menu.MChara.LateUpdate に回避策を適用しました（有効={Enabled.Value}）。");
            }
            catch (Exception ex)
            {
                PatcherPlugin.Logger.LogWarning($"{Tag} 適用に失敗しました: {ex.Message}");
            }
        }

        private static bool Prefix(object __instance)
        {
            if (PatcherPlugin.IsQuitting || !Enabled.Value || __instance == null) return true;
            try
            {
                if (!IsDestroyed(_refTrs.GetValue(__instance))) return true;

                object ai = _ai.Invoke(__instance, null);
                var cha = ai == null ? null : _cha.Invoke(ai, null) as ChaControl;
                if (cha == null) return true;   // キャラごと無い: 元の処理に任せる

                Transform spine3 = GetSpine3(ai);
                if (spine3 == null)
                {
                    if (_skipped++ == 0)
                        PatcherPlugin.Logger.LogInfo($"{Tag} {cha.gameObject.name} のキャラメニューの基準の骨が破棄されました。CtrlBones の探し直しを待ちます（frame {Time.frameCount}）。");
                    if (_skipped < FallbackFrames) return false;
                    spine3 = cha.transform;
                    PatcherPlugin.Logger.LogWarning($"{Tag} {cha.gameObject.name} の背骨が戻らないため、キャラメニューをキャラの根元に付けます（frame {Time.frameCount}）。");
                }

                _refTrs.SetValue(__instance, spine3);
                PatcherPlugin.Logger.LogInfo($"{Tag} {cha.gameObject.name} のキャラメニューの基準の骨を覚え直しました（待ったフレーム {_skipped}。frame {Time.frameCount}）。");
                _skipped = 0;
                return true;
            }
            catch (Exception ex)
            {
                PatcherPlugin.Logger.LogWarning($"{Tag} 処理中に例外（元の処理を続けます）: {ex.Message}");
                return true;
            }
        }

        /// <summary>今の Ai.ChaCore.BoneCtrl.Spine.spine3.trs。途中が無いか破棄されていれば null。</summary>
        private static Transform GetSpine3(object ai)
        {
            object core = _chaCore.Invoke(ai, null);
            object bones = core == null ? null : _boneCtrl.Invoke(core, null);
            if (bones == null || (bones is UnityEngine.Object uo && uo == null)) return null;
            object spine = _spine.Invoke(bones, null);
            object spine3 = spine == null ? null : _spine3.GetValue(spine);
            var trs = spine3 == null ? null : _trs.GetValue(spine3) as Transform;
            return trs == null ? null : trs;
        }

        private static bool IsDestroyed(object v)
        {
            var uo = v as UnityEngine.Object;
            return !ReferenceEquals(uo, null) && uo == null;
        }
    }
}
