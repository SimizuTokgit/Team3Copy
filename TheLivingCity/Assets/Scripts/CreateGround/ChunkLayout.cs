using System.Collections.Generic;
using UnityEngine;

//清水
//地面1枚に置いた障害物を調べて、遊びやすく整える
//・細い障害物（木・電柱・標識の柱など）は ObstacleInfo を付けて、ぶつかったときの HP の減りを小さくする（減速は同じ）
//  細い物は「通れる隙間」の計算には入れない（当たっても止まらないので）
//・前の地面から続く「必ず通れる道」を1本決めて、そこをふさぐ障害物をどける
//・アイテムを置ける場所（障害物の中ではない場所）を教える
public class ChunkLayout
{
    //当たり判定1つ分（地面1枚のローカル座標）
    private class Block
    {
        public Transform Unit;   //どけるときに消すまとまり（マップの中の障害物1つ）
        public Collider Collider;
        public Vector3 Min;
        public Vector3 Max;
        public bool Protected;   //高速道路（どけない。必ず通れる道は柱のあいだを通す）
    }

    private readonly GroundAutomatically _chunk;
    private readonly List<Block> _blocks = new List<Block>();
    private readonly List<Block> _smallBlocks = new List<Block>(); //細い障害物（隙間の計算には入れない）
    private readonly List<Rect> _noItemAreas = new List<Rect>(); //アイテムを置かない場所（ジャンプ台の下など）

    public float CorridorStartX { get; private set; }
    public float CorridorEndX { get; private set; }
    //清水 道の途中の曲がり角（x が奥行き z、y が横の位置 x）。無ければ始まりから終わりまで1回だけ曲がる
    private readonly List<Vector2> _bends = new List<Vector2>();
    public float CorridorWidth { get; private set; }

    //この太さより細い障害物は「細い物」として扱う（m）
    public const float SmallSize = 1.2f;
    //プレイヤーが走る高さ（地面からこの高さまでにある物がじゃまになる）
    private const float RunHeight = 3.5f;

    public ChunkLayout(GroundAutomatically chunk)
    {
        _chunk = chunk;
    }

    /// <summary>
    /// 地面の子にある障害物の当たり判定を集める。細い障害物は HP の減りを smallDamageRate 倍にする
    /// </summary>
    public void Collect(float smallDamageRate)
    {
        _blocks.Clear();
        _smallBlocks.Clear();

        int obstacleLayer = LayerMask.NameToLayer("Obstacle");
        int deadLayer = LayerMask.NameToLayer("Dead");

        //まとまりごとに当たり判定をまとめる
        Dictionary<Transform, List<Block>> units = new Dictionary<Transform, List<Block>>();

        foreach (Collider col in _chunk.GetComponentsInChildren<Collider>())
        {
            if (!col.enabled) continue;
            int layer = col.gameObject.layer;
            if (layer != obstacleLayer && layer != deadLayer) continue;
            if (col.GetComponentInParent<BossHazard>()) continue;

            Transform unit = FindUnit(col.transform);
            if (!unit) continue;

            Block block = new Block { Unit = unit, Collider = col, Protected = col.GetComponentInParent<HighwayPiece>() != null };
            if (!GetLocalBounds(col, out block.Min, out block.Max)) continue;

            if (!units.TryGetValue(unit, out List<Block> list))
            {
                list = new List<Block>();
                units.Add(unit, list);
            }
            list.Add(block);
        }

        foreach (KeyValuePair<Transform, List<Block>> pair in units)
        {
            Vector3 min = pair.Value[0].Min;
            Vector3 max = pair.Value[0].Max;
            foreach (Block b in pair.Value)
            {
                min = Vector3.Min(min, b.Min);
                max = Vector3.Max(max, b.Max);
            }

            //細い物は当たっても HP があまり減らないようにして、隙間の計算からは外す
            bool isSmall = max.x - min.x < SmallSize && max.z - min.z < SmallSize;
            if (isSmall && !IsMapRoot(pair.Key))
            {
                ObstacleInfo info = pair.Key.GetComponent<ObstacleInfo>();
                if (!info) info = pair.Key.gameObject.AddComponent<ObstacleInfo>();
                info.IsSmall = true;
                if (info.DamageRate < 0f) info.DamageRate = smallDamageRate;

                _smallBlocks.AddRange(pair.Value);
                continue;
            }

            _blocks.AddRange(pair.Value);
        }
    }

    /// <summary>
    /// 必ず通れる道を決めて、ふさいでいる障害物をどける
    /// </summary>
    public void ClearCorridor(float startX, float width, float maxDrift, float margin)
    {
        CorridorStartX = startX;
        CorridorWidth = width;
        _bends.Clear();

        float roadWidth = _chunk.ChunkWidth;
        float minX = margin + width * 0.5f;
        float maxX = roadWidth - margin - width * 0.5f;

        //道の終わりの候補を並べて、どかす量が一番少ないものを選ぶ
        float bestEnd = Mathf.Clamp(startX, minX, maxX);
        float bestCost = float.MaxValue;
        const int candidates = 9;
        for (int i = 0; i < candidates; i++)
        {
            float end = Mathf.Lerp(minX, maxX, i / (candidates - 1f));
            if (Mathf.Abs(end - startX) > maxDrift) continue;

            float cost = 0f;
            foreach (Block b in _blocks)
            {
                if (!Blocks(b, startX, end)) continue;
                //清水 高速道路の柱はどけられないので、ほかに道があればそちらにする
                if (b.Protected) cost += 1000f;
                else cost += 1f + (b.Max.x - b.Min.x) * (b.Max.z - b.Min.z) * 0.01f;
            }
            //同じくらいなら少しだけ道を曲げる（毎回まっすぐだと単調）
            cost += Random.value * 0.5f;

            if (cost < bestCost)
            {
                bestCost = cost;
                bestEnd = end;
            }
        }
        ClearCorridorTo(startX, bestEnd, width);
    }

    /// <summary>
    /// 清水 道の終わりが決まっているとき（町の並べ方で、先に道を決めて並べたとき）
    /// 並べるときに道をあけてあるので、ここでどける物はふつう無い（念のため）
    /// </summary>
    public void ClearCorridorTo(float startX, float endX, float width, IList<Vector2> bends = null)
    {
        CorridorStartX = startX;
        CorridorEndX = endX;
        CorridorWidth = width;
        _bends.Clear();
        if (bends != null) _bends.AddRange(bends);

        //ふさいでいるまとまりを消す（必ず通れる道は細い物も置かない）
        RemoveUnits(b => Blocks(b, CorridorStartX, CorridorEndX));
        RemoveSmall(b => Blocks(b, CorridorStartX, CorridorEndX));
    }

    //細い物のうち条件に当てはまるものを消す
    private void RemoveSmall(System.Predicate<Block> match)
    {
        HashSet<Transform> remove = new HashSet<Transform>();
        foreach (Block b in _smallBlocks)
        {
            if (b.Unit && match(b)) remove.Add(b.Unit);
        }
        foreach (Transform unit in remove)
        {
            Object.Destroy(unit.gameObject);
        }
        _smallBlocks.RemoveAll(b => remove.Contains(b.Unit));
    }

    /// <summary>
    /// 清水 四角い範囲（ローカル座標）にかかる障害物をどけて、そこにはアイテムも置かない（ジャンプ台を置くときなど）
    /// </summary>
    public void ClearArea(Rect area)
    {
        RemoveUnits(b => b.Max.x > area.xMin && b.Min.x < area.xMax && b.Max.z > area.yMin && b.Min.z < area.yMax);
        RemoveSmall(b => b.Max.x > area.xMin && b.Min.x < area.xMax && b.Max.z > area.yMin && b.Min.z < area.yMax);
        _noItemAreas.Add(area);
    }

    //条件に当てはまる当たり判定のまとまりを消す
    private void RemoveUnits(System.Predicate<Block> match)
    {
        HashSet<Transform> remove = new HashSet<Transform>();
        foreach (Block b in _blocks)
        {
            if (!match(b)) continue;

            //清水 高速道路は消さない。どうしても道がふさがるときだけ、ふさいでいる当たり判定を切る
            if (b.Protected)
            {
                if (b.Collider) b.Collider.enabled = false;
                continue;
            }
            remove.Add(b.Unit);
        }

        //消したものの上に乗っていた物も一緒に消す（宙に浮かないように）
        foreach (Transform unit in new List<Transform>(remove))
        {
            RemoveStackedOn(unit, remove);
        }

        foreach (Transform unit in remove)
        {
            if (!unit) continue;

            //マップそのものに付いている当たり判定なら、マップごと消さずに当たり判定だけ切る
            if (IsMapRoot(unit))
            {
                foreach (Block b in _blocks)
                {
                    if (b.Unit == unit && b.Collider && match(b)) b.Collider.enabled = false;
                }
                continue;
            }

            Object.Destroy(unit.gameObject);
        }
        //消した物と、当たり判定を切った物はもう数えない
        _blocks.RemoveAll(b => (remove.Contains(b.Unit) && !IsMapRoot(b.Unit)) || (b.Collider && !b.Collider.enabled));
    }

    private bool IsMapRoot(Transform unit)
    {
        //カタログで置いた障害物（ObstacleInfo 付き）はマップではなく障害物1つ
        return unit.parent == _chunk.transform && unit.childCount > 0 && !unit.GetComponent<ObstacleInfo>();
    }

    /// <summary>
    /// 道の真ん中のx（ローカル座標）
    /// </summary>
    public float CorridorX(float localZ)
    {
        return PathX(CorridorStartX, CorridorEndX, _bends, _chunk.ChunkLength, localZ);
    }

    /// <summary>
    /// 清水 道の形：始まり → 曲がり角 → … → 終わり を、それぞれなめらかに（SmoothStep で）つなぐ
    /// bends の x は奥行き z、y は横の位置。曲がり角が無ければ今までと同じ1回だけ曲がる道
    /// （町の並べ方 StreetPatterns も同じ式を使う）
    /// </summary>
    public static float PathX(float startX, float endX, IList<Vector2> bends, float length, float z)
    {
        float z0 = 0f;
        float x0 = startX;
        int n = bends == null ? 0 : bends.Count;
        for (int i = 0; i <= n; i++)
        {
            float z1 = i < n ? bends[i].x : length;
            float x1 = i < n ? bends[i].y : endX;
            if (z <= z1 || i == n)
            {
                float t = z1 > z0 ? Mathf.Clamp01((z - z0) / (z1 - z0)) : 1f;
                return Mathf.Lerp(x0, x1, Mathf.SmoothStep(0f, 1f, t));
            }
            z0 = z1;
            x0 = x1;
        }
        return endX;
    }

    /// <summary>
    /// 清水 奥行き za〜zb のあいだで、道の真ん中が通るxのいちばん左と右
    /// （曲がり角と曲がり角のあいだは一方向にしか動かないので、はしと曲がり角だけ見ればよい）
    /// </summary>
    public static void PathRange(float startX, float endX, IList<Vector2> bends, float length, float za, float zb, out float min, out float max)
    {
        float a = PathX(startX, endX, bends, length, za);
        float b = PathX(startX, endX, bends, length, zb);
        min = Mathf.Min(a, b);
        max = Mathf.Max(a, b);
        if (bends == null) return;
        foreach (Vector2 bend in bends)
        {
            if (bend.x <= za || bend.x >= zb) continue;
            min = Mathf.Min(min, bend.y);
            max = Mathf.Max(max, bend.y);
        }
    }

    /// <summary>
    /// この場所に障害物が無いか（アイテムを置ける場所か）
    /// </summary>
    public bool IsFree(float localX, float localZ, float radius)
    {
        foreach (Rect area in _noItemAreas)
        {
            if (area.Contains(new Vector2(localX, localZ))) return false;
        }

        float ground = _chunk.GetLocalHeight(localX, localZ);
        foreach (Block b in AllBlocks())
        {
            if (!b.Unit) continue;
            if (localX + radius < b.Min.x || localX - radius > b.Max.x) continue;
            if (localZ + radius < b.Min.z || localZ - radius > b.Max.z) continue;
            if (b.Max.y < ground - 0.5f || b.Min.y > ground + RunHeight) continue;
            return false;
        }
        return true;
    }

    private IEnumerable<Block> AllBlocks()
    {
        foreach (Block b in _blocks) yield return b;
        foreach (Block b in _smallBlocks) yield return b;
    }

    //この当たり判定が道をふさいでいるか
    private bool Blocks(Block b, float startX, float endX)
    {
        if (!b.Unit) return false;

        //地面から走る高さまでにかかっていなければ、下をくぐれる・上を飛び越えられる
        if (!TouchesRunBand(b)) return false;

        //その奥行きの間で道が通るxの範囲
        float zMin = Mathf.Clamp(b.Min.z, 0f, _chunk.ChunkLength);
        float zMax = Mathf.Clamp(b.Max.z, 0f, _chunk.ChunkLength);
        if (b.Max.z < 0f || b.Min.z > _chunk.ChunkLength) return false;

        //清水 曲がり角があっても、そのあいだで道がいちばん左・右に来る所までを見る
        PathRange(startX, endX, _bends, _chunk.ChunkLength, zMin, zMax, out float cMin, out float cMax);
        float half = CorridorWidth * 0.5f;
        float left = cMin - half;
        float right = cMax + half;

        return b.Max.x > left && b.Min.x < right;
    }

    //障害物の下の地面（四すみと真ん中）のどこかで、走る高さにかかっているか
    private bool TouchesRunBand(Block b)
    {
        float cx = (b.Min.x + b.Max.x) * 0.5f;
        float cz = (b.Min.z + b.Max.z) * 0.5f;
        float low = float.MaxValue;
        float high = float.MinValue;
        foreach (Vector2 p in new[] { new Vector2(cx, cz), new Vector2(b.Min.x, b.Min.z), new Vector2(b.Max.x, b.Min.z), new Vector2(b.Min.x, b.Max.z), new Vector2(b.Max.x, b.Max.z) })
        {
            float g = _chunk.GetLocalHeight(p.x, p.y);
            low = Mathf.Min(low, g);
            high = Mathf.Max(high, g);
        }
        return b.Max.y >= low - 0.5f && b.Min.y <= high + RunHeight;
    }

    /// <summary>
    /// 清水 道を奥行き step ごとに輪切りにして、地面に接した障害物で横一面ふさがっている列がないか調べる
    /// 通れる隙間が minGap より狭い列があれば、いちばん少ない撤去で隙間が開く障害物をどける
    /// </summary>
    public void EnsureGaps(float minGap, float step, float margin)
    {
        float width = _chunk.ChunkWidth;
        for (float z = 0f; z < _chunk.ChunkLength; z += step)
        {
            //この列にかかっている、地面に接した障害物
            List<Block> row = _blocks.FindAll(b => b.Unit && b.Max.z > z && b.Min.z < z + step && TouchesRunBand(b));
            if (row.Count == 0) continue;

            HashSet<Transform> removed = new HashSet<Transform>();
            while (WidestGap(row, removed, margin, width - margin) < minGap)
            {
                //どれを1つどければ隙間がいちばん広がるか
                Transform best = null;
                float bestGap = -1f;
                foreach (Block b in row)
                {
                    if (removed.Contains(b.Unit) || b.Protected) continue; //清水 高速道路はどけない
                    removed.Add(b.Unit);
                    float gap = WidestGap(row, removed, margin, width - margin);
                    removed.Remove(b.Unit);
                    if (gap > bestGap)
                    {
                        bestGap = gap;
                        best = b.Unit;
                    }
                }
                if (!best) break;
                removed.Add(best);
            }

            if (removed.Count > 0) RemoveUnits(b => removed.Contains(b.Unit));
        }
    }

    //障害物のあいだの、いちばん広い隙間（x）
    private static float WidestGap(List<Block> row, HashSet<Transform> removed, float left, float right)
    {
        List<Vector2> spans = new List<Vector2>();
        foreach (Block b in row)
        {
            if (removed.Contains(b.Unit) || (b.Collider && !b.Collider.enabled)) continue;
            spans.Add(new Vector2(b.Min.x, b.Max.x));
        }
        spans.Sort((a, c) => a.x.CompareTo(c.x));

        float widest = 0f;
        float cursor = left;
        foreach (Vector2 s in spans)
        {
            widest = Mathf.Max(widest, Mathf.Min(s.x, right) - cursor);
            cursor = Mathf.Max(cursor, s.y);
            if (cursor >= right) break;
        }
        return Mathf.Max(widest, right - cursor);
    }

    private void RemoveStackedOn(Transform unit, HashSet<Transform> remove)
    {
        Vector3 min = Vector3.positiveInfinity;
        Vector3 max = Vector3.negativeInfinity;
        foreach (Block b in _blocks)
        {
            if (b.Unit != unit) continue;
            min = Vector3.Min(min, b.Min);
            max = Vector3.Max(max, b.Max);
        }
        if (min.x > max.x) return;

        Transform parent = unit.parent;
        if (!parent || parent == _chunk.transform) return;

        foreach (Transform other in parent)
        {
            if (other == unit || remove.Contains(other)) continue;
            //清水 高速道路の上に乗っている物は、下の建物を消しても高速道路に乗ったまま
            if (other.GetComponent<HighwayPiece>()) continue;

            //半分より上にある物だけ「上に乗っている」とみなす（高架の下の木などは残す）
            Vector3 local = _chunk.transform.InverseTransformPoint(other.position);
            float middle = (min.y + max.y) * 0.5f;
            bool onTop = local.x >= min.x && local.x <= max.x && local.z >= min.z && local.z <= max.z && local.y > middle;
            if (onTop) remove.Add(other);
        }
    }

    //当たり判定が属する「障害物1つ」を探す（地面 → マップ → 障害物 の、障害物の階層）
    private Transform FindUnit(Transform t)
    {
        Transform chunk = _chunk.transform;
        if (t == chunk) return null;

        Transform top = t;
        while (top.parent && top.parent != chunk) top = top.parent;
        if (top.parent != chunk) return null;

        //壁はさわらない
        if (top.name == "LeftWall" || top.name == "RightWall") return null;

        //ObstacleInfo が付いていれば、それが障害物1つ（カタログで置いた物、細い物）
        for (Transform p = t; p != chunk; p = p.parent)
        {
            if (p.GetComponent<ObstacleInfo>()) return p;
        }

        //マップ（子が並んでいる）なら、その子が障害物1つ
        if (t == top || top.childCount == 0) return top;

        Transform unit = t;
        while (unit.parent != top) unit = unit.parent;
        return unit;
    }

    //当たり判定の範囲を地面1枚のローカル座標で求める
    private bool GetLocalBounds(Collider col, out Vector3 min, out Vector3 max)
    {
        min = Vector3.positiveInfinity;
        max = Vector3.negativeInfinity;

        if (col is BoxCollider box)
        {
            Vector3 half = box.size * 0.5f;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = box.center + new Vector3(
                    (i & 1) == 0 ? -half.x : half.x,
                    (i & 2) == 0 ? -half.y : half.y,
                    (i & 4) == 0 ? -half.z : half.z);
                Vector3 local = _chunk.transform.InverseTransformPoint(box.transform.TransformPoint(corner));
                min = Vector3.Min(min, local);
                max = Vector3.Max(max, local);
            }
            return true;
        }

        //箱以外は見た目の大きさで代わりにする
        Renderer r = col.GetComponentInChildren<Renderer>();
        if (!r) return false;
        Bounds bounds = r.bounds;
        min = _chunk.transform.InverseTransformPoint(bounds.min);
        max = _chunk.transform.InverseTransformPoint(bounds.max);
        return true;
    }
}
