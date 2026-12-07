using System.Collections.Generic;
using UnityEngine;

//清水
//道に置く障害物の一覧（カタログ）
//マップのプレハブを手で組むかわりに、ここに障害物を1つずつ登録しておくと、地面ができるたびに自動で並べる
//・新しい障害物を足す：Entries に1行足してプレハブ（モデルそのままでもよい）を入れるだけ
//・出やすさ：Weight、数：Count〜、間隔：MinSpacing
//・置いた後は ChunkLayout が「必ず通れる隙間」を空けるので、詰む並びにはならない
//Project ウィンドウで 右クリック → Create → TheLivingCity → Obstacle Catalog で新しく作れる
[CreateAssetMenu(menuName = "TheLivingCity/Obstacle Catalog", fileName = "ObstacleCatalog")]
public class ObstacleCatalog : ScriptableObject
{
    //清水 町の並べ方（StreetPatterns）で、どこに使うか
    public enum ObstacleRole
    {
        Auto,      //名前で決める（Building・House・Shop・Station → 建物、Train・Car・Truck → 乗り物、Arch → アーチ、それ以外 → 細い物）
        Building,  //建物：路地の壁にする
        Small,     //細い物（木・電柱・標識）：車線の区切りにする
        Prop,      //中くらいの物（看板など）：車線の中に置いてじゃまにする
        Vehicle,   //乗り物：車線の中に置いてじゃまにする
        Arch,      //くぐれる鉄塔：くぐる門にする
        Decor,     //飾り（線路など）：当たり判定を付けずに地面に置く
        Landmark,  //大きな目印（風車など）：ばらまきと、道のはしだけに置く
    }

    [System.Serializable]
    public class Entry
    {
        public string Name;
        public GameObject Prefab;
        [Min(0)] public int Weight = 10;                    //出やすさ
        [Tooltip("HPの減りの倍率。-1 なら大きさで自動（細い物は小さく）")]
        public float DamageRate = -1f;
        public Vector2 ScaleRange = Vector2.one;            //大きさのばらつき（最小, 最大）
        [Tooltip("向きを何度ずつ回すか。0 なら回さない、360 なら完全にランダム")]
        public float YawStep = 90f;
        public float HeightOffset = 0f;                     //地面からの高さのずれ（埋めたいときはマイナス）
        [Tooltip("感電触手のボス戦（中ボス2）のときだけ出す（触手が巻き付いた物など）")]
        public bool ElectricBattleOnly = false;
        [Tooltip("町の並べ方で、どこに使うか")]
        public ObstacleRole Role = ObstacleRole.Auto;
        [Tooltip("町の並べ方の中だけで使う（ばらまきでは出さない）。くぐる鉄塔や線路など")]
        public bool PatternOnly = false;
    }

    public List<Entry> Entries = new List<Entry>();

    [Header("地面1枚（96m）に置く数")]
    public int CountEasy = 13;
    public int CountNormal = 19;
    public int CountHard = 24;

    [Header("置き方")]
    public float MinSpacing = 6f;   //障害物どうしの最低の間隔
    public float EdgeMargin = 3f;   //道の端からどれだけ離すか

    public int GetCount(GenerateObstacle.Difficulty difficulty)
    {
        switch (difficulty)
        {
            case GenerateObstacle.Difficulty.Easy: return CountEasy;
            case GenerateObstacle.Difficulty.Hard: return CountHard;
            default: return CountNormal;
        }
    }

    /// <summary>
    /// 出やすさに合わせて1つ選ぶ（ばらまき用。町の並べ方の中だけで使う物は選ばない）
    /// </summary>
    public Entry Pick(bool electricBattle = false)
    {
        return PickWhere(e => CanUse(e, electricBattle) && !e.PatternOnly);
    }

    /// <summary>
    /// 清水 使い道（役割）を決めて、出やすさに合わせて1つ選ぶ（町の並べ方用）
    /// </summary>
    public Entry Pick(ObstacleRole role, bool electricBattle = false)
    {
        return PickWhere(e => CanUse(e, electricBattle) && GetRole(e) == role);
    }

    /// <summary>
    /// 清水 名前の一部が一致する物を選ぶ（線路の上に電車を置くときなど）
    /// </summary>
    public Entry Find(ObstacleRole role, string namePart)
    {
        return PickWhere(e => CanUse(e, false) && GetRole(e) == role
            && e.Name != null && e.Name.IndexOf(namePart, System.StringComparison.OrdinalIgnoreCase) >= 0);
    }

    private Entry PickWhere(System.Predicate<Entry> match)
    {
        int total = 0;
        foreach (Entry e in Entries)
        {
            if (match(e)) total += e.Weight;
        }
        if (total <= 0) return null;

        int r = Random.Range(0, total);
        foreach (Entry e in Entries)
        {
            if (!match(e)) continue;
            if (r < e.Weight) return e;
            r -= e.Weight;
        }
        return null;
    }

    /// <summary>
    /// 清水 役割。Auto なら名前で決める（新しく足した物も、名前が分かりやすければそのまま使える）
    /// </summary>
    public static ObstacleRole GetRole(Entry e)
    {
        if (e.Role != ObstacleRole.Auto) return e.Role;

        string name = (e.Name ?? "") + " " + (e.Prefab ? e.Prefab.name : "");
        if (Has(name, "arch")) return ObstacleRole.Arch;
        if (Has(name, "building") || Has(name, "house") || Has(name, "shop") || Has(name, "station")) return ObstacleRole.Building;
        if (Has(name, "train") || Has(name, "car") || Has(name, "truck")) return ObstacleRole.Vehicle;
        return ObstacleRole.Small;
    }

    private static bool Has(string s, string part)
    {
        return s.IndexOf(part, System.StringComparison.OrdinalIgnoreCase) >= 0;
    }

    //清水 感電触手のボス戦でだけ出す物は、それ以外では選ばない
    private static bool CanUse(Entry e, bool electricBattle)
    {
        return e != null && e.Prefab && e.Weight > 0 && (electricBattle || !e.ElectricBattleOnly);
    }
}
