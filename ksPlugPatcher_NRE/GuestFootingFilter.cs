using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;

namespace ksPlugPatcher_NRE
{
    /// <summary>
    /// 体位を選ぶたびに招待キャラが浮き上がり、天井を超える問題（0.15.0）。
    ///
    /// 原因: ksPlug の WSpace.TestPos（招待キャラの足場を決める処理）は、真下に探して最初に当たった物を足場にする。
    ///   キャラの体として外すのは ksPlug 自身の当たり判定（ChaTools.ColDefinition）と Mover だけで、ほかは名前が WSpace.ColliderFilters に
    ///   含まれなければ足場になる。KKS_ClothCycler は全キャラの cf_hit_* の下に「ClothCyclerCollision」という当たり判定（トリガーではない）を作るので、
    ///   体位の変更の Mover.TestContact で、しゃがんだ自分の頭・胸・背中が足場になり、変更のたびに 0.4〜0.9m ずつ上がる。
    ///   ClothCycler を外すと起きない。
    ///
    /// 対策: ksPlug（ksPlugVR）の WSpace.ColliderFilters（public static List&lt;string&gt;。名前に含まれるかで判定し、TestPos の下の探索と周りの8点の確認の両方が見る）に、
    ///   設定の名前を足す。ksPlug のメソッドは書き換えない。設定を変えたら、前に足した名前を外して足し直す（ゲーム中に切り替え可）。
    ///   MeetObstacle も同じ一覧を見るが、キャラの下の当たり判定は元から除いているので変わらない。
    /// </summary>
    internal static class GuestFootingFilter
    {
        private const string Tag = "[GuestFootingFilter]";

        internal static ConfigEntry<string> ExtraColliderFilters;

        private static List<string> _filters;   // ksPlug の WSpace.ColliderFilters（同じインスタンス）
        private static readonly List<string> Added = new List<string>();

        internal static void BindConfig(ConfigFile config)
        {
            ExtraColliderFilters = config.Bind(
                "GuestFootingFilter", "ExtraColliderFilters", "ClothCyclerCollision",
                "ksPlug が招待キャラの足場にしない当たり判定の名前（カンマ区切り。名前にこの文字列が含まれれば外す）を、ksPlug の一覧（WSpace.ColliderFilters）に足します（0.15.0）。" +
                "既定の ClothCyclerCollision は KKS_ClothCycler がキャラの体に付ける当たり判定で、これが足場になると体位を選ぶたびに招待キャラが浮き上がります。" +
                "空にすると何も足しません（元のまま）。ゲーム中に切り替えられます（次に足場を決めるときから効きます）。");
            ExtraColliderFilters.SettingChanged += (s, e) => Apply();
        }

        /// <summary>Start で、動作中のモードの ksPlug のアセンブリから WSpace.ColliderFilters を引いて、設定の名前を足す。</summary>
        internal static void TryApply(Assembly asm, string root)
        {
            try
            {
                Type wspace = asm?.GetType(root + ".Tools.WSpace");
                FieldInfo field = wspace?.GetField("ColliderFilters", BindingFlags.Public | BindingFlags.Static);
                _filters = field?.GetValue(null) as List<string>;
                if (_filters == null)
                {
                    PatcherPlugin.Logger.LogWarning($"{Tag} {root}.Tools.WSpace.ColliderFilters が見つからないため適用しません。");
                    return;
                }
                Apply();
            }
            catch (Exception ex)
            {
                _filters = null;
                PatcherPlugin.Logger.LogWarning($"{Tag} 適用できませんでした（ksPlug の足場の判定は元のまま）: {ex.Message}");
            }
        }

        private static void Apply()
        {
            if (_filters == null) return;
            foreach (string name in Added) _filters.Remove(name);
            Added.Clear();
            IEnumerable<string> wanted = (ExtraColliderFilters.Value ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).Distinct();
            foreach (string name in wanted)
            {
                if (_filters.Contains(name)) continue;   // ksPlug が元から持つ名前は外さないように、足した物だけを覚える
                _filters.Add(name);
                Added.Add(name);
            }
            PatcherPlugin.Logger.LogInfo($"{Tag} ksPlug の足場にしない当たり判定の名前に {(Added.Count == 0 ? "何も足していません" : string.Join("、", Added.ToArray()) + " を足しました")}（一覧は {_filters.Count}個）。");
        }
    }
}
