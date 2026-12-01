using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ksPlugPatcher_NRE
{
    /// <summary>
    /// マップの床の見た目に当たり判定が無いと、招待キャラがその下の地面（か ksPlug の床の板）に置かれて床に埋まる問題（0.16.0）。
    /// kPlugPatcher_InviteChrID v1.25.0 の MapFloorColliders（KK）を KKS に移したもの。
    ///
    /// 【原因】
    ///   ksPlug の WSpace.TestPos は、真下に探して最初に当たったキャラ以外の当たり判定を足場にする（無ければ ksPlug の床の板 ksPlugGround）。
    ///   床の見た目に当たり判定の無いマップでは、床を素通りして下の地面や板に置かれる。主の女性・男はマップの H の位置で置かれるので床の上にいる。
    ///   例: Project DIVA H-Map Collection の駅 PDHM076 のホーム K1Z_station_home_01/02（1.234m 下の地面に置かれる）、
    ///   バスの車内 MHM_REAL_001 の床 BM0070101_02_0・BM0070101_03_0（0.318m 下の ksPlugGround に置かれる）。
    ///
    /// 【処理】
    ///   シーンが読み込まれたら、そのシーンの見た目のメッシュのうち、名前に設定のキーワードを含み、同じ GameObject に当たり判定の無い物に、
    ///   子の GameObject「ksPlugPatcher_floor」を作り、同じメッシュの MeshCollider を付ける（位置・回転・大きさ・レイヤーは親と同じ）。マップのファイルは書き換えない。
    ///   ksPlug は名前で床を見分けない（ColliderFilters に含まれる名前だけを外す）ので、子の名前はそれに当たらない物にした。
    ///   設定を変えると、読み込まれているシーンに付け直す（足した子を全部消してから付ける）。
    /// </summary>
    internal static class MapFloorColliders
    {
        private const string Tag = "[MapFloorColliders]";
        internal const string ChildName = "ksPlugPatcher_floor";

        internal static ConfigEntry<string> FloorMeshKeywords;

        internal static void BindConfig(ConfigFile config)
        {
            FloorMeshKeywords = config.Bind(
                "MapFloorColliders", "FloorMeshKeywords", "station_home,BM0070101_0",
                "マップの床の見た目に当たり判定を足すメッシュの名前のキーワード（カンマ区切り。名前にこの文字列を含む物）（0.16.0）。" +
                "ksPlug は当たり判定の無い床には招待キャラを置けず、下の地面などに置くので埋まって見えます。" +
                "既定の station_home は Project DIVA H-Map Collection の駅のマップ（PDHM076）のホーム、BM0070101_0 はバスの車内（MHM_REAL_001）の床。" +
                "名前は、招待キャラの足より上の見た目のメッシュの名前です（ゲームのツールなどで確認できます）。空にすると何も足しません。ゲーム中に切り替えられます（読み込まれているマップに付け直します）。");
            FloorMeshKeywords.SettingChanged += (s, e) => Reapply();
        }

        internal static void TryApply()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            PatcherPlugin.Logger.LogInfo($"{Tag} シーンの読み込みで床の見た目に当たり判定を足します（キーワード: {Describe()}）。");
        }

        private static string[] Keywords()
        {
            return (FloorMeshKeywords.Value ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).Distinct().ToArray();
        }

        private static string Describe()
        {
            string[] k = Keywords();
            return k.Length == 0 ? "なし" : string.Join("、", k);
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            try { Apply(scene, "シーンの読み込み"); }
            catch (Exception ex) { PatcherPlugin.Logger.LogWarning($"{Tag} 当たり判定を足せませんでした（元のまま）: {ex.Message}"); }
        }

        private static void Reapply()
        {
            try
            {
                for (int i = 0; i < SceneManager.sceneCount; i++)
                {
                    Scene scene = SceneManager.GetSceneAt(i);
                    if (!scene.isLoaded) continue;
                    int removed = 0;
                    foreach (GameObject root in scene.GetRootGameObjects())
                        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                            if (t != null && t.name == ChildName) { UnityEngine.Object.Destroy(t.gameObject); removed++; }
                    if (removed > 0) PatcherPlugin.Logger.LogInfo($"{Tag} 設定の変更で、シーン {scene.name} の足した当たり判定 {removed}個を外しました。");
                    Apply(scene, "設定の変更", skipExisting: false);
                }
            }
            catch (Exception ex) { PatcherPlugin.Logger.LogWarning($"{Tag} 付け直せませんでした: {ex.Message}"); }
        }

        private static void Apply(Scene scene, string reason, bool skipExisting = true)
        {
            string[] keywords = Keywords();
            if (keywords.Length == 0 || !scene.isLoaded) return;
            var added = new List<string>();
            var skipped = new List<string>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (r == null || !keywords.Any(k => r.name.Contains(k))) continue;
                    if (skipExisting && r.transform.Find(ChildName) != null) continue;
                    if (r.GetComponent<Collider>() != null) { skipped.Add($"{r.name}（当たり判定あり）"); continue; }
                    MeshFilter mf = r.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null) { skipped.Add($"{r.name}（メッシュなし）"); continue; }

                    var child = new GameObject(ChildName);
                    child.layer = r.gameObject.layer;
                    child.transform.SetParent(r.transform, false);
                    var mc = child.AddComponent<MeshCollider>();
                    mc.sharedMesh = mf.sharedMesh;
                    Bounds b = mc.bounds;
                    added.Add($"{r.name}（上面 y={b.max.y:F3}、大きさ {b.size.x:F1}×{b.size.z:F1}）");
                }
            }
            if (added.Count == 0 && skipped.Count == 0) return;
            PatcherPlugin.Logger.LogInfo($"{Tag} {reason}（シーン {scene.name}）: 当たり判定を足した {added.Count}個" +
                                         (added.Count > 0 ? $": {string.Join("、", added.ToArray())}" : "") +
                                         (skipped.Count > 0 ? $" / 足さなかった {skipped.Count}個: {string.Join("、", skipped.ToArray())}" : ""));
        }
    }
}
