using System;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace ksPlugPatcher_NRE
{
    /// <summary>
    /// ksPlug で招待した男性キャラが、女性の声で話す問題（0.17.0）。
    ///
    /// 原因: ksPlug は男性の招待キャラにも女性用の性格を割り当て（AIGuest.DefineBoyPersonality）、女性と同じ CtrlFace で声を鳴らす。
    ///   挨拶・キス・触られた・脱衣・消した時などに鳴り、ksPlug の設定で止められるのはエッチ中の声（BoySpeakInAct）だけ。
    ///
    /// 対策: ksPlug が声を鳴らす2つの関数（Character.AI.Speak、Character.CtrlFace.StaticSpeak）の Postfix で、話したのが男性の招待キャラなら、
    ///   ゲームが作った AudioSource を mute にし、口の動き（SetLipSync）も外す。
    ///   - 再生は止めない。ksPlug の CtrlFace は、声の AudioSource が無い間、毎フレーム声と表情を出し直すため、止めると ksPlug の動きが変わる。
    ///   - volume ではなく mute を使う。Manager.Voice は再生中、毎フレーム volume を設定の値に戻す（Voice.Play_Standby）。
    ///   - Manager.Voice.Play は再生のたびに新しい AudioSource を作るので、ほかの声には影響しない。KAV は同じ AudioSource のクリップを入れ替えるので、それも鳴らない。
    ///   - 男性の招待キャラ = 男性（sex 0）で、キャラに ksPlug の AIGuest が付いている。主役の女性（AIMain）、女性の招待キャラ、
    ///     ksPlug の男性用キャラメイクの見本の声（MakerCtrl。AIGuest が無い）は変えない。
    /// </summary>
    internal static class GuestBoyVoiceMute
    {
        private const string Tag = "[GuestBoyVoice]";

        internal static ConfigEntry<bool> MuteGuestBoyVoices;

        /// <summary>
        /// 消音した声を1つずつログに出す（確認用）。0.17.0 では設定にあったが、0.17.1 で設定から外した。
        /// 調べ直すときだけ true にしてビルドする。
        /// </summary>
        private static readonly bool LogMutedVoices = false;

        private static Type _guestType;
        private static int _mutedCount;

        internal static void BindConfig(ConfigFile config)
        {
            MuteGuestBoyVoices = config.Bind(
                "GuestBoyVoice", "MuteGuestBoyVoices", true,
                "ksPlug で招待した男性キャラの声（挨拶・キス・触られた時・脱衣・消した時・エッチ中など。ksPlug は女性用の声を使います）を消音します（0.17.0）。" +
                "口も動かしません。主役の女性・女性の招待キャラの声は変わりません。false にすると ksPlug のまま話します。ゲーム中に切り替えられます（次に話すときから効きます）。");
        }

        /// <summary>Start で、動作中のモードの ksPlug のアセンブリから型を引いて当てる。ksPlug が無ければ何もしない。</summary>
        internal static void TryApply(Harmony harmony, Assembly asm, string root)
        {
            if (asm == null) return;
            try
            {
                _guestType = asm.GetType(root + ".Character.AIGuest");
                Type ai = asm.GetType(root + ".Character.AI");
                Type face = asm.GetType(root + ".Character.CtrlFace");

                // AI.Speak(ref AudioSource source, ChaControl cha, Transform voiceTrans, Voices.Clip clip, bool mute)
                MethodInfo speak = ai?.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                    .FirstOrDefault(m => m.Name == "Speak" && m.ReturnType == typeof(void) && HasParams(m, typeof(AudioSource).MakeByRefType(), typeof(ChaControl), typeof(Transform)));
                // CtrlFace.StaticSpeak(Voices.Clip clip, ChaControl cha, Transform voiceTrs, bool force) : AudioSource
                MethodInfo staticSpeak = face?.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                    .FirstOrDefault(m => m.Name == "StaticSpeak" && m.ReturnType == typeof(AudioSource) && m.GetParameters().Length == 4 && m.GetParameters()[1].ParameterType == typeof(ChaControl));

                if (_guestType == null || speak == null || staticSpeak == null)
                {
                    PatcherPlugin.Logger.LogWarning($"{Tag} ksPlug の型が見つからないため適用しません（AIGuest {_guestType != null}、AI.Speak {speak != null}、CtrlFace.StaticSpeak {staticSpeak != null}）。");
                    return;
                }
                harmony.Patch(speak, postfix: new HarmonyMethod(typeof(GuestBoyVoiceMute), nameof(SpeakPostfix)));
                harmony.Patch(staticSpeak, postfix: new HarmonyMethod(typeof(GuestBoyVoiceMute), nameof(StaticSpeakPostfix)));
                PatcherPlugin.Logger.LogInfo($"{Tag} {root}.Character.AI.Speak と CtrlFace.StaticSpeak に当てました（男性の招待キャラの声の消音: {MuteGuestBoyVoices.Value}）。");
            }
            catch (Exception ex)
            {
                PatcherPlugin.Logger.LogWarning($"{Tag} 適用できませんでした（ksPlug の声は元のまま）: {ex.Message}");
            }
        }

        private static bool HasParams(MethodInfo m, params Type[] head)
        {
            ParameterInfo[] ps = m.GetParameters();
            if (ps.Length < head.Length) return false;
            for (int i = 0; i < head.Length; i++)
                if (ps[i].ParameterType != head[i]) return false;
            return true;
        }

        private static void SpeakPostfix(ref AudioSource source, ChaControl cha)
        {
            MuteIfGuestBoy(source, cha, "Speak");
        }

        private static void StaticSpeakPostfix(ChaControl cha, AudioSource __result)
        {
            MuteIfGuestBoy(__result, cha, "StaticSpeak");
        }

        private static void MuteIfGuestBoy(AudioSource source, ChaControl cha, string from)
        {
            try
            {
                if (!MuteGuestBoyVoices.Value || source == null || cha == null) return;
                // chaFile が無い（解放・再初期化の途中の）キャラは何もしない（0.17.2。cha.sex は chaFile.parameter を読むので NRE になる）
                ChaFileParameter param = cha.chaFile != null ? cha.chaFile.parameter : null;
                if (param == null) return;
                if (param.sex != 0 || cha.GetComponent(_guestType) == null) return;
                source.mute = true;
                DetachLipSync(cha);
                _mutedCount++;
                if (LogMutedVoices)
                {
                    string clip = source.clip != null ? source.clip.name : "?";
                    PatcherPlugin.Logger.LogInfo($"{Tag} {param.fullname} の声 {clip} を消音しました（{from}、累計 {_mutedCount}）。");
                }
            }
            catch (Exception ex)
            {
                WarnMuteFailed(ex, cha, source, from);
            }
        }

        private static System.Reflection.MethodInfo _asVoiceSetter;
        private static bool _asVoiceSearched;

        /// <summary>
        /// 口の動きの元の AudioSource を外す（0.17.4）。ChaControl.SetLipSync(null) は asVoice に null を入れるだけだが、
        /// KeyboardShortcuts（KKS_KeyboardShortcuts 0.1.08）が SetLipSync に audio.pitch を読む Prefix を当てていて、null を渡すと NullReferenceException になる。
        /// そこで SetLipSync を呼ばず、プロパティ asVoice（非公開の set）に直接 null を入れる（無ければ従来どおり SetLipSync(null)）。
        /// </summary>
        private static void DetachLipSync(ChaControl cha)
        {
            if (!_asVoiceSearched)
            {
                _asVoiceSearched = true;
                _asVoiceSetter = HarmonyLib.AccessTools.PropertySetter(typeof(ChaControl), "asVoice");
            }
            if (_asVoiceSetter != null) _asVoiceSetter.Invoke(cha, new object[] { null });
            else cha.SetLipSync(null);
        }

        private static string _lastWarnKey;
        private static float _lastWarnTime = -999f;
        private static int _suppressedWarns;

        /// <summary>消音の失敗を、例外の型・スタックの先頭・キャラの状態つきで警告に出す（0.17.2）。同じ原因は 30 秒に 1 回だけ（抑えた回数も出す）。</summary>
        private static void WarnMuteFailed(Exception ex, ChaControl cha, AudioSource source, string from)
        {
            try
            {
                string[] lines = (ex.StackTrace ?? string.Empty).Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
                string top = lines.Length > 0 ? lines[0].Trim() : "?";
                string key = ex.GetType().Name + "|" + top;
                float now = Time.realtimeSinceStartup;
                if (key == _lastWarnKey && now - _lastWarnTime < 30f)
                {
                    _suppressedWarns++;
                    return;
                }
                string frames = string.Join(" / ", lines.Take(3).Select(l => l.Trim()).ToArray());
                string name = "?";
                string state = "?";
                try
                {
                    bool alive = cha != null;
                    name = alive ? cha.name : "(破棄済み)";
                    state = alive
                        ? $"chaFile={(cha.chaFile != null)}、parameter={(cha.chaFile != null && cha.chaFile.parameter != null)}、AIGuest={(_guestType != null && cha.GetComponent(_guestType) != null)}、activeInHierarchy={cha.gameObject.activeInHierarchy}"
                        : "-";
                }
                catch (Exception)
                {
                }
                bool srcAlive = source != null;
                PatcherPlugin.Logger.LogWarning($"{Tag} 消音できませんでした（{from}）: {ex.GetType().Name}: {ex.Message} | {frames} | キャラ={name}（{state}）、source={(srcAlive ? "あり" : "なし")}、同じ原因で抑えた回数={_suppressedWarns}");
                _lastWarnKey = key;
                _lastWarnTime = now;
                _suppressedWarns = 0;
            }
            catch (Exception)
            {
            }
        }
    }
}
