using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace ksPlugPatcher_NRE
{
    /// <summary>
    /// ksPlugVR の衣装一覧（<c>Menu.SubMChara.MCosplay</c>）を、H のたびに全部作り直さずに使い回す（0.12.0、VR のみ）。
    /// kPlugPatcher_InviteChrID 1.23.0 の CacheVRCoordinateList を ksPlugVR 向けに移したもの。
    ///
    /// 【元の処理】
    ///   H の開始（ksPlugVR の Dealer の初期化）のたびに MCosplay.Init が DefaultData/coordinate と UserData/coordinate の全カードを
    ///   ChaFileCoordinate.LoadFile で完全に読み、PNG を読み直してサムネイルのテクスチャと材質を作り直す。古いテクスチャと材質は破棄されない。
    ///   一覧で使われるのは、名前・ファイルのパス・サムネイルの材質だけ。衣装を着せるときは ksPlugVR がファイルから読み直す。
    ///
    /// 【方法】
    ///   - MCosplay.Init の前で、元と同じ順（Illusion.Utils.File.GetAllFiles、DefaultData → UserData）にファイルを並べ、前回から大きさと更新日時が変わっていないカードは前回の項目を使い回す。
    ///   - 新しい・変わったカードだけを読む。衣装カードかどうかは、ゲーム本体の ChaFileCoordinate.LoadFile と同じ順で先頭（PNG の後の番号・識別子・版・名前・データの長さ）を読んで決める
    ///     （中身のデータの展開と ExtendedSave の読み込みはしない）。サムネイルは元と同じく PNG から作る（CPU 側の写しは捨てる）。
    ///   - 消えた・変わったカードの古いテクスチャと材質は破棄する。一覧の項目の coordinate は空の ChaFileCoordinate にする。
    ///   - 無効のときは元の処理の所要時間をログに出す（比べるため）。型・フィールドが想定と違えば当てない。途中で失敗したら、その回は元の処理に任せ、この起動の間は使わない。
    /// </summary>
    internal static class VRCoordinateListCache
    {
        private const string Tag = "[CoordListCache]";
        private const BindingFlags S = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags I = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        internal static ConfigEntry<bool> Enabled;

        private sealed class Entry
        {
            internal long Length, WriteTicks;
            internal object Info;   // MCosplay.CoordInfo。衣装カードでなければ null
            internal Texture2D Texture;
            internal Material Material;
        }

        private static readonly Dictionary<string, Entry> Cache = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private static bool _failed;
        private static Type _infoType;
        private static FieldInfo _list, _name, _path, _coordinate, _mat;
        private static MethodInfo _lastString;
        private static Stopwatch _original;

        internal static void BindConfig(ConfigFile config)
        {
            Enabled = config.Bind("VRCoordinateList", "CacheVRCoordinateList", true,
                "VR のみ（0.12.0）。ksPlugVR の衣装一覧は、H に入るたびに DefaultData・UserData の coordinate の全カードを完全に読み直し、サムネイルを作り直します（古いサムネイルは破棄されません）。" +
                "有効にすると、前回から変わっていないカードは前回の項目を使い回し、新しい・変わったカードだけを読みます。衣装を着せるときは今までどおりファイルから読みます。" +
                "無効のときは元の処理の所要時間をログに出します。ゲーム中に切り替え可（次に一覧を作るときから）。");
        }

        internal static void TryApply(Harmony harmony, Assembly asm, string root)
        {
            if (root != "ksPlugVR") return;
            try
            {
                Type cosplay = asm.GetType("ksPlugVR.Menu.SubMChara.MCosplay");
                if (cosplay == null)
                {
                    PatcherPlugin.Logger.LogInfo($"{Tag} この ksPlugVR には衣装一覧（MCosplay）が無いため、適用しません。");
                    return;
                }
                _infoType = cosplay.GetNestedType("CoordInfo", BindingFlags.Public | BindingFlags.NonPublic);
                MethodInfo init = cosplay.GetMethod("Init", S, null, Type.EmptyTypes, null);
                _list = cosplay.GetField("infosMainCoord", S);
                Type helper = asm.GetType("ksPlugVR.Helper");
                _lastString = helper != null ? helper.GetMethod("GetLastString", S, null, new[] { typeof(string), typeof(string), typeof(bool) }, null) : null;
                if (_infoType != null)
                {
                    _name = _infoType.GetField("name", I);
                    _path = _infoType.GetField("fileFullPath", I);
                    _coordinate = _infoType.GetField("coordinate", I);
                    _mat = _infoType.GetField("mat", I);
                }
                Type listType = _infoType != null ? typeof(List<>).MakeGenericType(_infoType) : null;
                if (init == null || init.ReturnType != typeof(void) || _list == null || _list.FieldType != listType || _lastString == null || _lastString.ReturnType != typeof(string)
                    || _name == null || _name.FieldType != typeof(string) || _path == null || _path.FieldType != typeof(string)
                    || _coordinate == null || _coordinate.FieldType != typeof(ChaFileCoordinate) || _mat == null || _mat.FieldType != typeof(Material)
                    || _infoType.GetConstructor(Type.EmptyTypes) == null)
                {
                    PatcherPlugin.Logger.LogWarning($"{Tag} ksPlugVR の MCosplay が想定の形でないため、適用しません。");
                    return;
                }
                harmony.Patch(init, prefix: new HarmonyMethod(AccessTools.Method(typeof(VRCoordinateListCache), nameof(InitPrefix))),
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(VRCoordinateListCache), nameof(InitPostfix))));
                PatcherPlugin.Logger.LogInfo($"{Tag} ksPlugVR の MCosplay.Init に当てました（有効={Enabled.Value}）。");
            }
            catch (Exception ex)
            {
                PatcherPlugin.Logger.LogWarning($"{Tag} 適用に失敗しました: {ex.Message}");
            }
        }

        private static bool InitPrefix()
        {
            _original = null;
            if (!_failed && Enabled.Value)
            {
                try
                {
                    Build();
                    return false;
                }
                catch (Exception ex)
                {
                    _failed = true;
                    PatcherPlugin.Logger.LogWarning($"{Tag} 失敗したので、元の処理に任せます（この起動の間は使いません）: {ex}");
                }
            }
            _original = Stopwatch.StartNew();
            return true;
        }

        private static void InitPostfix()
        {
            if (_original == null) return;
            try
            {
                var list = _list.GetValue(null) as IList;
                PatcherPlugin.Logger.LogInfo($"{Tag} 元の処理で衣装一覧を作りました: {(list != null ? list.Count : -1)}件 {_original.Elapsed.TotalMilliseconds:F0}ms（使い回しは無効）");
            }
            catch { }
            _original = null;
        }

        private static void Build()
        {
            var sw = Stopwatch.StartNew();
            var files = new List<string>();
            if (Directory.Exists("DefaultData/coordinate/")) Illusion.Utils.File.GetAllFiles("DefaultData/coordinate/", "*.png", ref files);
            string user = UserData.Path + "coordinate/";
            if (Directory.Exists(user)) Illusion.Utils.File.GetAllFiles(user, "*.png", ref files);

            var list = (IList)Activator.CreateInstance(_list.FieldType);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            int reused = 0, loaded = 0, notCards = 0, dropped = 0;
            foreach (string file in files)
            {
                if (!seen.Add(file)) continue;
                var fi = new FileInfo(file);
                long length = fi.Length, ticks = fi.LastWriteTimeUtc.Ticks;
                if (Cache.TryGetValue(file, out Entry entry) && entry.Length == length && entry.WriteTicks == ticks)
                {
                    if (entry.Info != null) { list.Add(entry.Info); reused++; } else notCards++;
                    continue;
                }
                if (entry != null) { Destroy(entry); dropped++; }
                entry = Load(file, length, ticks);
                Cache[file] = entry;
                if (entry.Info != null) { list.Add(entry.Info); loaded++; } else notCards++;
            }
            foreach (string gone in new List<string>(Cache.Keys))
            {
                if (seen.Contains(gone)) continue;
                Destroy(Cache[gone]);
                Cache.Remove(gone);
                dropped++;
            }
            _list.SetValue(null, list);
            PatcherPlugin.Logger.LogInfo($"{Tag} 衣装一覧: {list.Count}件（使い回し {reused}・読んだ {loaded}・衣装カードでない {notCards}・破棄 {dropped}）{sw.Elapsed.TotalMilliseconds:F0}ms");
        }

        private static Entry Load(string file, long length, long ticks)
        {
            var entry = new Entry { Length = length, WriteTicks = ticks };
            if (!IsCoordinateCard(file)) return entry;
            byte[] png = PngFile.LoadPngBytes(file);
            if (png == null) return entry;
            Texture2D texture = PngAssist.ChangeTextureFromByte(png, 0, 0);
            if (texture == null) return entry;
            texture.Apply(false, true);   // サムネイルは表示だけに使うので、CPU 側の写しは捨てる
            var material = new Material(Shader.Find("UI/Default")) { mainTexture = texture };
            object info = Activator.CreateInstance(_infoType);
            _name.SetValue(info, (string)_lastString.Invoke(null, new object[] { file, "/", true }));
            _path.SetValue(info, file);
            _coordinate.SetValue(info, new ChaFileCoordinate());
            _mat.SetValue(info, material);
            entry.Info = info; entry.Texture = texture; entry.Material = material;
            return entry;
        }

        /// <summary>ゲーム本体の ChaFileCoordinate.LoadFile(Stream) と同じ順に、データの展開の手前まで読む。</summary>
        private static bool IsCoordinateCard(string file)
        {
            try
            {
                using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read))
                using (var br = new BinaryReader(stream))
                {
                    PngFile.SkipPng(br);
                    if (br.BaseStream.Length - br.BaseStream.Position == 0) return false;
                    if (br.ReadInt32() > 100) return false;
                    if (br.ReadString() != "【KoiKatuClothes】") return false;
                    var version = new Version(br.ReadString());
                    if (0 > ChaFileDefine.ChaFileClothesVersion.CompareTo(version)) return false;
                    br.ReadString();   // 衣装の名前
                    int count = br.ReadInt32();
                    return count >= 0 && count <= br.BaseStream.Length - br.BaseStream.Position;
                }
            }
            catch (EndOfStreamException) { return false; }
            catch (ArgumentException) { return false; }   // 版の文字列が壊れている
            catch (FormatException) { return false; }
            catch (OverflowException) { return false; }
        }

        private static void Destroy(Entry entry)
        {
            if (entry.Material != null) UnityEngine.Object.Destroy(entry.Material);
            if (entry.Texture != null) UnityEngine.Object.Destroy(entry.Texture);
        }
    }
}
