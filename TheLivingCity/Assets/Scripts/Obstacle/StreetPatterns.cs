using System.Collections.Generic;
using UnityEngine;
using Role = ObstacleCatalog.ObstacleRole;

//清水
//地面1枚を「町の通り」として組み立てる
//・ただ散らばすのではなく、奥行きを区間に分けて、区間ごとに形を決めて並べる
//  ビルの壁と路地 / 電柱・並木で区切った車線（線路・止まっている車） / 鉄塔のアーチくぐり / 今まで通りのばらまき
//  まとまり / 通せんぼ（大きい物で道を横切る壁）
//・先に「必ず通れる道」（ChunkLayout と同じ曲がり方）を決めて、その道をあけるように並べる
//  なので、あとで ChunkLayout がどける物はほとんど出ない
//・カタログの Role（役割）で、どの物をどこに使うかを決める
public class StreetPatterns
{
    public struct Settings
    {
        public float CorridorWidth;
        public float CorridorDrift;
        public float CorridorMargin;
        public GenerateObstacle.Difficulty Difficulty;
    }

    private enum Pattern
    {
        Alley,   //ビルの壁と路地
        Lanes,   //電柱・並木の車線
        Arches,  //鉄塔のアーチくぐり
        Scatter, //ばらまき
        Clusters, //清水 まとまり（建物・車・看板のまわりに小物をよせて、道のまわりにばらばらに置く）
        Barrier,  //清水 通せんぼ（建物・電車・トラックを横にならべて、道を横切る壁にする）
    }

    //清水 先に決めておく区間（奥行き Z0〜Z1、そのあとに Gap だけ空ける）
    private struct Section
    {
        public Pattern Pattern;
        public float Z0;
        public float Z1;
        public float Gap;
    }

    //車線1本（必ず通れる道からのきょり）
    private struct Lane
    {
        public int Side;      //-1 左、1 右
        public float Offset;  //必ず通れる道の真ん中から、車線の真ん中まで
    }

    private readonly GenerateObstacle _owner;
    private readonly GroundAutomatically _chunk;
    private readonly ObstacleCatalog _catalog;

    private Settings _s;
    private float _w;      //地面1枚の幅
    private float _l;      //地面1枚の長さ
    private float _start;  //必ず通れる道の始まりのx
    private float _end;    //必ず通れる道の終わりのx
    private float _half;   //必ず通れる道の幅の半分
    private readonly List<Rect> _used = new List<Rect>(); //置いた物の場所（x, z）。重ならないように
    private readonly List<Vector2> _bends = new List<Vector2>(); //清水 道の途中の曲がり角（x が奥行き z、y が横の位置）

    /// <summary>清水 Build で決めた道の曲がり角（ChunkLayout にも同じ形の道を渡す）</summary>
    public IList<Vector2> Bends => _bends;

    //線路の1本の長さ（地面に合わせて傾けるので短めに区切る）
    private const float RailPiece = 8f;

    public StreetPatterns(GenerateObstacle owner, GroundAutomatically chunk, ObstacleCatalog catalog)
    {
        _owner = owner;
        _chunk = chunk;
        _catalog = catalog;
    }

    /// <summary>
    /// 地面1枚分を並べる。返すのは必ず通れる道の終わりのx（並べられなければ null）
    /// keepOut：ほかの物を置かない場所（高速道路の下りる坂など）
    /// avoid：必ず通れる道を通さない場所（高速道路の柱・低い坂）
    /// </summary>
    public float? Build(float corridorStart, Settings s, List<Rect> keepOut, List<Rect> avoid)
    {
        _s = s;
        _w = _chunk.ChunkWidth;
        _l = _chunk.ChunkLength;
        _half = s.CorridorWidth * 0.5f;
        _used.Clear();
        _bends.Clear();
        if (keepOut != null) _used.AddRange(keepOut);

        bool hasBuilding = _catalog.Pick(Role.Building) != null;
        bool hasSmall = _catalog.Pick(Role.Small) != null;
        bool hasArch = _catalog.Pick(Role.Arch) != null;
        if (!hasBuilding && !hasSmall) return null;

        _start = corridorStart;
        //柱や坂をさけて通せないときは、今まで通りばらまく（道は ChunkLayout がさがす）
        float? end = ChooseEnd(corridorStart, avoid);
        if (!end.HasValue) return null;
        _end = end.Value;

        //奥行きを区間に分けて、区間ごとに形を決める
        //清水 先に区間を全部決めて、道の曲がり角を決めてから並べる（並べる物が曲がった道をよけられるように）
        List<Section> plan = new List<Section>();
        float z = Random.Range(3f, 8f);
        Pattern last = Pattern.Scatter;
        for (int guard = 0; guard < 8 && z < _l - 12f; guard++)
        {
            Pattern p = PickPattern(last, hasBuilding, hasSmall, hasArch);
            float len = Mathf.Min(SectionLength(p), _l - 2f - z);
            if (len < 12f) break;

            float gap = Random.Range(3f, 7f); //区間のあいだは少し空ける（息をつく所）（清水 すき間が目立つので 5〜10 → 3〜7）
            plan.Add(new Section { Pattern = p, Z0 = z, Z1 = z + len, Gap = gap });
            last = p;
            z += len + gap;
        }

        MakeBends(plan, avoid);

        foreach (Section sec in plan)
        {
            //置けなかったら今まで通りばらまく
            if (!BuildSection(sec.Pattern, sec.Z0, sec.Z1)) BuildSection(Pattern.Scatter, sec.Z0, sec.Z1);
            //たまに道のはしに大きな目印を置く
            if (Random.value < 0.3f) PlaceEdgeLandmark(sec.Z1, sec.Z1 + sec.Gap);
        }
        return _end;
    }

    /// <summary>
    /// 清水 まとまり・ばらまきの区間で、道を左右に曲げる（まっすぐな空き地が見えて、通り道がすぐ分かってしまわないように）
    /// 曲がる量は、前の曲がり角からのきょり × BendRate まで（ハンドルを切って間に合う量）
    /// </summary>
    private void MakeBends(List<Section> plan, List<Rect> avoid)
    {
        _bends.Clear();
        //高速道路の柱や坂があるときは曲げない（柱をさけて決めた道のまま）
        if (avoid != null && avoid.Count > 0) return;

        float minX = _s.CorridorMargin + _half;
        float maxX = _w - _s.CorridorMargin - _half;
        float lastZ = 0f;
        float lastX = _start;
        int dir = Random.value < 0.5f ? -1 : 1;

        foreach (Section sec in plan)
        {
            //路地・車線・アーチは今まで通り。通せんぼは曲げて、壁ごとに抜け道の場所をずらす
            if (sec.Pattern != Pattern.Clusters && sec.Pattern != Pattern.Scatter && sec.Pattern != Pattern.Barrier) continue;

            int count = sec.Z1 - sec.Z0 > 30f ? 2 : 1;
            for (int k = 0; k < count; k++)
            {
                float bz = Mathf.Lerp(sec.Z0, sec.Z1, (k + Random.Range(0.3f, 0.7f)) / count);
                float reach = (bz - lastZ) * BendRate();
                if (reach < 4f) continue;

                float shift = Random.Range(0.5f, 1f) * reach;
                float bx = lastX + dir * shift;
                if (bx < minX || bx > maxX) //かべに当たるなら反対へ
                {
                    dir = -dir;
                    bx = lastX + dir * shift;
                }
                bx = Mathf.Clamp(bx, minX, maxX);
                if (Mathf.Abs(bx - lastX) < 3f) continue;

                _bends.Add(new Vector2(bz, bx));
                lastZ = bz;
                lastX = bx;
                dir = -dir; //次は反対へ曲げる（ジグザグ）
            }
        }

        //最後の曲がり角から地面の終わりまでに曲がりきれるように、終わりを近づける
        float endReach = (_l - lastZ) * BendRate();
        _end = Mathf.Clamp(_end, lastX - endReach, lastX + endReach);
    }

    // ===============================
    // 必ず通れる道（ChunkLayout.CorridorX と同じ形）
    // ===============================

    private float C(float z)
    {
        return ChunkLayout.PathX(_start, _end, _bends, _l, z);
    }

    //清水 曲がり角があっても、そのあいだで道がいちばん左・右に来る所までを見る
    private float MinC(float z0, float z1)
    {
        ChunkLayout.PathRange(_start, _end, _bends, _l, z0, z1, out float min, out _);
        return min;
    }

    private float MaxC(float z0, float z1)
    {
        ChunkLayout.PathRange(_start, _end, _bends, _l, z0, z1, out _, out float max);
        return max;
    }

    private float Slope(float z)
    {
        return (C(z + 1f) - C(z - 1f)) * 0.5f;
    }

    //道の終わりを決める（通したくない場所はさける）
    private float? ChooseEnd(float start, List<Rect> avoid)
    {
        float minX = _s.CorridorMargin + _half;
        float maxX = _w - _s.CorridorMargin - _half;

        List<float> ok = new List<float>();
        const int candidates = 9;
        for (int i = 0; i < candidates; i++)
        {
            float end = Mathf.Lerp(minX, maxX, i / (candidates - 1f));
            if (Mathf.Abs(end - start) > _s.CorridorDrift) continue;
            if (avoid != null && avoid.Exists(a => CorridorHits(start, end, a))) continue;
            ok.Add(end);
        }
        if (ok.Count == 0)
        {
            if (avoid != null && avoid.Count > 0) return null;
            return Mathf.Clamp(start + Random.Range(-_s.CorridorDrift, _s.CorridorDrift), minX, maxX);
        }
        return ok[Random.Range(0, ok.Count)];
    }

    private bool CorridorHits(float start, float end, Rect area)
    {
        for (float z = area.yMin; z <= area.yMax; z += 2f)
        {
            float c = Mathf.Lerp(start, end, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(z / _l)));
            if (c + _half + 0.5f > area.xMin && c - _half - 0.5f < area.xMax) return true;
        }
        return false;
    }

    // ===============================
    // 区間
    // ===============================

    private Pattern PickPattern(Pattern last, bool hasBuilding, bool hasSmall, bool hasArch)
    {
        float[] w =
        {
            //清水 道に沿って並ぶ形（路地・車線）は通り道が分かりやすいので減らして、まとまりを多めにする
            //清水 細い物ばかりになる車線・ばらまきは減らして、大きい物の通せんぼを足した
            hasBuilding ? 1.5f : 0f, //Alley
            hasSmall ? 0.6f : 0f,    //Lanes
            hasArch ? 1.5f : 0f,     //Arches
            0.8f,                    //Scatter
            3.5f,                    //Clusters
            hasBuilding ? 2.5f : 0f, //Barrier
        };
        //同じ形が続かないように
        w[(int)last] *= last == Pattern.Clusters ? 0.6f : 0.2f; //まとまりは続いてもよい

        float total = 0f;
        foreach (float v in w) total += v;
        float r = Random.value * total;
        for (int i = 0; i < w.Length; i++)
        {
            if (r < w[i]) return (Pattern)i;
            r -= w[i];
        }
        return Pattern.Scatter;
    }

    private float SectionLength(Pattern p)
    {
        switch (p)
        {
            case Pattern.Alley: return Random.Range(18f, 34f);
            case Pattern.Lanes: return Random.Range(26f, 44f);
            case Pattern.Arches: return Random.Range(24f, 48f);
            case Pattern.Clusters: return Random.Range(22f, 40f);
            case Pattern.Barrier: return Random.Range(34f, 52f);
            default: return Random.Range(14f, 24f);
        }
    }

    private bool BuildSection(Pattern p, float z0, float z1)
    {
        switch (p)
        {
            case Pattern.Alley: return BuildAlley(z0, z1);
            case Pattern.Lanes: return BuildLanes(z0, z1);
            case Pattern.Arches: return BuildArches(z0, z1);
            case Pattern.Clusters: return BuildClusters(z0, z1);
            case Pattern.Barrier: return BuildBarrier(z0, z1);
            default:
                int count = Mathf.RoundToInt(_catalog.GetCount(_s.Difficulty) * (z1 - z0) / _l);
                _owner.ScatterRange(z0 + 3f, z1 - 3f, Mathf.Max(1, count), false);
                return true;
        }
    }

    // ===============================
    // ビルの壁と路地
    // 道の両側に建物をすき間なく並べて壁にする。道に沿った路地のほかに、ときどき横道と2本目の路地をあける
    // ===============================

    private bool BuildAlley(float z0, float z1)
    {
        float aw = Mathf.Max(AlleyWidth(), _s.CorridorWidth + 0.8f) * 0.5f;
        bool placed = false;

        for (int s = -1; s <= 1; s += 2)
        {
            int side = s;
            bool second = Random.value < SecondAlleyChance();
            float z = z0 + Random.Range(0f, 2f);
            for (int guard = 0; guard < 10 && z < z1 - 4f; guard++)
            {
                //清水 建物ごとに道からのはなれ方を変えて、壁をでこぼこにする（まっすぐな壁だと通り道がすぐ分かる）
                float jitter = Random.Range(0f, 4f);
                float depth = FillBand(side, z, z1, (a, b) => side < 0 ? MinC(a, b) - aw - jitter : MaxC(a, b) + aw + jitter, second, Role.Building, ref placed);
                if (depth <= 0f) break;

                //たまに横道（建物のあいだを空ける）
                z += depth + (Random.value < 0.25f ? Random.Range(6f, 8f) : Random.Range(0.3f, 1.2f));
            }
        }
        return placed;
    }

    /// <summary>
    /// 建物を1列、通りに面した所（edgeOf で決まるx）から壁に向かって並べる
    /// 返すのは通りに面した建物の奥行き（置けなければ 0）
    /// </summary>
    private float FillBand(int side, float z, float zLimit, System.Func<float, float, float> edgeOf, bool secondAlley, Role role, ref bool placed)
    {
        if (!TryMake(role, true, out GameObject obj, out Rect fp, out ObstacleCatalog.Entry entry)) return 0f;

        float depth = fp.height;
        if (z + depth > zLimit + depth * 0.4f)
        {
            GenerateObstacle.Discard(obj);
            return 0f;
        }

        float edge = edgeOf(z, z + depth);
        //壁までほとんど幅が無い
        if ((side < 0 && edge < 3f) || (side > 0 && edge > _w - 3f))
        {
            GenerateObstacle.Discard(obj);
            return 0f;
        }

        float px = side < 0 ? edge - fp.xMax : edge - fp.xMin;
        float pz = z - fp.yMin;
        Rect r = Move(fp, px, pz);
        if (!Fits(r, true))
        {
            GenerateObstacle.Discard(obj);
            return depth;
        }
        Commit(obj, entry, px, pz, r);
        placed = true;

        //壁に向かって外側にも並べる（ときどき2本目の路地をあける）
        float outer = side < 0 ? r.xMin : r.xMax;
        bool gapLeft = secondAlley;
        for (int i = 0; i < 4; i++)
        {
            float room = side < 0 ? outer : _w - outer;
            if (room < 3f) break;
            if (gapLeft && room > 15f)
            {
                outer += side * Random.Range(7f, 9f);
                gapLeft = false;
                continue;
            }

            if (!TryMake(role, true, out GameObject o2, out Rect f2, out ObstacleCatalog.Entry e2)) break;
            float space = Random.Range(0.2f, 1f);
            float bx = side < 0 ? outer - space - f2.xMax : outer + space - f2.xMin;
            float bz = z - f2.yMin;
            Rect r2 = Move(f2, bx, bz);

            //壁の外にはみ出しすぎる・ほかの物とかさなるなら、ここで終わり
            float over = side < 0 ? -r2.xMin : r2.xMax - _w;
            if (over > r2.width * 0.45f || !Fits(r2, true))
            {
                GenerateObstacle.Discard(o2);
                break;
            }
            Commit(o2, e2, bx, bz, r2);
            outer = side < 0 ? r2.xMin : r2.xMax;
        }
        return depth;
    }

    // ===============================
    // 電柱・並木の車線
    // 必ず通れる道に沿って、細い物（木・電柱・標識）を等間隔に並べて車線を区切る
    // 外側の車線には、止まっている車や看板を置く。たまに線路をしいて電車を置く
    // 区切りはところどころ切れているので、車線を変えられる
    // ===============================

    private bool BuildLanes(float z0, float z1)
    {
        float laneW = LaneWidth();
        float d1 = _half + Random.Range(1.2f, 4.5f); //必ず通れる道のとなりの区切り（清水 道のすぐ横にそろわないように、はなれ方を毎回変える）
        bool placed = false;

        //使える車線（壁の内側に入るもの）
        List<Lane> lanes = new List<Lane>();
        for (int side = -1; side <= 1; side += 2)
        {
            for (int k = 0; k < 4; k++)
            {
                float inner = d1 + k * laneW;
                float outer = inner + laneW;
                bool inside = side < 0 ? MinC(z0, z1) - outer >= 1f : MaxC(z0, z1) + outer <= _w - 1f;
                if (!inside) break;
                lanes.Add(new Lane { Side = side, Offset = (inner + outer) * 0.5f });
            }
        }

        //先に大きい物（線路・乗り物）を置いて、区切りの柱はそれとかさならない所に並べる
        int rail = -1;
        if (lanes.Count > 0 && Random.value < RailChance() && _catalog.Pick(Role.Decor) != null)
        {
            rail = Random.Range(0, lanes.Count);
            List<Rect> railArea = new List<Rect>();
            if (LayRails(lanes[rail], z0, z1, railArea))
            {
                placed = true;
                //線路の上に電車を置いてから、線路の場所をうめる（電車が線路とかさなって置けなくならないように）
                ObstacleCatalog.Entry train = _catalog.Find(Role.Vehicle, "train");
                if (train != null && Random.value < 0.65f) placed |= PlaceInLane(lanes[rail], z0, z1, train);
                _used.AddRange(railArea);
            }
        }

        for (int i = 0; i < lanes.Count; i++)
        {
            if (i == rail) continue;
            int tries = (z1 - z0) > 30f ? 2 : 1;
            for (int t = 0; t < tries; t++)
            {
                if (Random.value >= VehicleChance()) continue;
                ObstacleCatalog.Entry e = _catalog.Pick(Random.value < 0.75f ? Role.Vehicle : Role.Prop);
                if (e != null) placed |= PlaceInLane(lanes[i], z0, z1, e);
            }
        }

        //区切りの柱（清水 細い物が多すぎるので、道に近い2列だけにした）
        for (int side = -1; side <= 1; side += 2)
        {
            for (int k = 0; k < 2; k++)
            {
                float offset = d1 + k * laneW;
                bool inside = side < 0 ? MinC(z0, z1) - offset >= 1.5f : MaxC(z0, z1) + offset <= _w - 1.5f;
                if (!inside) break;
                placed |= PlaceDivider(side, offset, z0, z1, k == 0);
            }
        }
        return placed;
    }

    //区切りの柱を1列。1列は同じ種類でそろえる
    private bool PlaceDivider(int side, float offset, float z0, float z1, bool nextToCorridor)
    {
        ObstacleCatalog.Entry e = _catalog.Pick(Role.Small);
        if (e == null) return false;

        float spacing = Random.Range(9f, 13f); //清水 6.5〜9 → 9〜13（細い物を減らす）
        float scale = Random.Range(e.ScaleRange.x, e.ScaleRange.y);
        float yaw = side < 0 ? 180f : 0f; //信号の腕などが道の方を向くように
        float skip = nextToCorridor ? 0.3f : 0.15f; //ところどころ切る（車線を変えられるように）
        bool placed = false;

        for (float z = z0 + Random.Range(0f, spacing * 0.5f); z <= z1; z += spacing)
        {
            if (Random.value < skip) continue;
            float x = C(z) + side * offset;
            Rect r = new Rect(x - 0.4f, z - 0.4f, 0.8f, 0.8f);
            if (!Fits(r, true)) continue;

            GameObject obj = _owner.CreateEntry(e, yaw, scale, true);
            _owner.Commit(obj, x, z, e.HeightOffset);
            _used.Add(r);
            placed = true;
        }
        return placed;
    }

    //車線の中に1つ置く（乗り物は道に沿った向きにする）
    private bool PlaceInLane(Lane lane, float z0, float z1, ObstacleCatalog.Entry e)
    {
        float scale = Random.Range(e.ScaleRange.x, e.ScaleRange.y);
        GameObject obj = _owner.CreateEntry(e, 0f, scale, true);
        Rect fp = Footprint(obj);
        //長い方を前後に向ける
        float baseYaw = fp.width > fp.height ? 90f : 0f;

        for (int t = 0; t < 4; t++)
        {
            float zc = Random.Range(z0, z1);
            float yaw = baseYaw + Mathf.Atan(Slope(zc)) * Mathf.Rad2Deg + (Random.value < 0.5f ? 180f : 0f);
            SetYaw(obj, e, yaw);
            fp = Footprint(obj);
            if (fp.height > z1 - z0 + 4f) break;

            zc = Mathf.Clamp(zc, z0 + fp.height * 0.5f, z1 - fp.height * 0.5f);
            float px = C(zc) + lane.Side * lane.Offset - fp.center.x;
            float pz = zc - fp.center.y;
            Rect r = Move(fp, px, pz);
            if (r.xMin < 0.5f || r.xMax > _w - 0.5f) continue;
            if (!Fits(r, true)) continue;

            Commit(obj, e, px, pz, r);
            return true;
        }
        GenerateObstacle.Discard(obj);
        return false;
    }

    //線路をしく（飾りなので当たり判定は付けない。地面に合わせて短く区切って傾ける）
    private bool LayRails(Lane lane, float z0, float z1, List<Rect> area)
    {
        ObstacleCatalog.Entry e = _catalog.Pick(Role.Decor);
        if (e == null) return false;

        GameObject piece = _owner.CreateEntry(e, 0f, 1f, false);
        Rect fp = Footprint(piece);
        float pieceLength = Mathf.Max(fp.height, fp.width);
        if (pieceLength < 1f)
        {
            GenerateObstacle.Discard(piece);
            return false;
        }
        //線路の長い方が前後になるように
        Quaternion baseRot = fp.width > fp.height ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.identity;
        Vector3 baseScale = e.Prefab.transform.localScale;

        for (float z = z0; z < z1 - 1f; z += RailPiece)
        {
            float za = z;
            float zb = Mathf.Min(z + RailPiece, z1);
            Vector3 a = new Vector3(C(za) + lane.Side * lane.Offset, 0f, za);
            Vector3 b = new Vector3(C(zb) + lane.Side * lane.Offset, 0f, zb);
            a.y = _chunk.GetLocalHeight(a.x, a.z);
            b.y = _chunk.GetLocalHeight(b.x, b.z);
            Vector3 dir = b - a;

            if (!piece) piece = _owner.CreateEntry(e, 0f, 1f, false);
            Transform t = piece.transform;
            t.localRotation = Quaternion.LookRotation(dir.normalized, Vector3.up) * baseRot * e.Prefab.transform.localRotation;
            t.localScale = Vector3.Scale(baseScale, new Vector3(1f, 1f, dir.magnitude / pieceLength * 1.02f));
            t.localPosition = (a + b) * 0.5f + Vector3.up * (0.05f + e.HeightOffset);
            _owner.CommitDecor(piece);
            piece = null;

            float x0 = Mathf.Min(a.x, b.x) - 1.5f;
            area.Add(new Rect(x0, za, Mathf.Abs(b.x - a.x) + 3f, zb - za));
        }
        if (piece) GenerateObstacle.Discard(piece);
        return true;
    }

    // ===============================
    // 鉄塔のアーチくぐり
    // 必ず通れる道の上に鉄塔を立てて、足のあいだをくぐらせる。鉄塔の両わきは建物でふさいで門にする
    // （たまに片側を細い物の柵にする：通れるけど少しHPが減る近道）
    // ===============================

    private bool BuildArches(float z0, float z1)
    {
        bool placed = false;
        float z = z0;
        for (int guard = 0; guard < 4; guard++)
        {
            ObstacleCatalog.Entry e = _catalog.Pick(Role.Arch);
            if (e == null) break;

            float scale = Random.Range(e.ScaleRange.x, e.ScaleRange.y);
            GameObject arch = _owner.CreateEntry(e, 0f, scale, true);
            OpenArch(arch);

            Rect fp = Footprint(arch);
            float zc = z + fp.height * 0.5f + 1f;
            if (zc + fp.height * 0.5f > z1 + 2f)
            {
                GenerateObstacle.Discard(arch);
                break;
            }

            //道の向きに合わせて回して、足のまん中を道のまん中に合わせる
            SetYaw(arch, e, Mathf.Atan(Slope(zc)) * Mathf.Rad2Deg);
            Vector2 center = LegCenter(arch);
            float px = C(zc) - center.x;
            float pz = zc - center.y;
            fp = Footprint(arch);
            Rect r = Move(fp, px, pz);

            if (!LegsClear(arch, px, pz) || !Fits(r, false))
            {
                GenerateObstacle.Discard(arch);
                z += 8f;
                continue;
            }
            Commit(arch, e, px, pz, r);
            placed = true;

            //両わきをふさいで門にする
            for (int s = -1; s <= 1; s += 2)
            {
                int side = s;
                float edge = side < 0 ? r.xMin - 0.3f : r.xMax + 0.3f;
                if (Random.value < 0.1f) //清水 細い物の柵は減らした（0.3 → 0.1）
                {
                    BuildFence(side, edge, zc);
                    continue;
                }
                Role role = _catalog.Pick(Role.Building) != null ? Role.Building : Role.Vehicle;
                FillBand(side, r.yMin, r.yMax, (a, b) => edge, false, role, ref placed);
            }

            z = r.yMax + Random.Range(10f, 16f);
            if (z > z1 - 8f) break;
        }
        return placed;
    }

    //細い物を一列に並べた柵（すき間は通れる）
    private void BuildFence(int side, float edge, float z)
    {
        ObstacleCatalog.Entry e = _catalog.Pick(Role.Small);
        if (e == null) return;
        float scale = Random.Range(e.ScaleRange.x, e.ScaleRange.y);
        for (float x = edge + side * 1.5f; side < 0 ? x > 1f : x < _w - 1f; x += side * 3.2f)
        {
            Rect r = new Rect(x - 0.4f, z - 0.4f, 0.8f, 0.8f);
            if (!Fits(r, true)) continue;
            GameObject obj = _owner.CreateEntry(e, 0f, scale, true);
            _owner.Commit(obj, x, z, e.HeightOffset);
            _used.Add(r);
        }
    }

    /// <summary>
    /// 鉄塔の足元の大きな箱の当たり判定を、4本の足に分ける（足のあいだをくぐれるように）
    /// </summary>
    private static void OpenArch(GameObject arch)
    {
        foreach (BoxCollider box in arch.GetComponentsInChildren<BoxCollider>())
        {
            Vector3 c = box.center;
            Vector3 size = box.size;
            bool isBase = box.enabled && size.x > 6f && size.z > 6f && c.y - size.y * 0.5f < 2f;
            if (!isBase) continue;

            const float leg = 1.2f;
            for (int i = 0; i < 4; i++)
            {
                BoxCollider post = box.gameObject.AddComponent<BoxCollider>();
                post.center = new Vector3(
                    c.x + ((i & 1) == 0 ? -1f : 1f) * (size.x * 0.5f - leg * 0.5f),
                    c.y,
                    c.z + ((i & 2) == 0 ? -1f : 1f) * (size.z * 0.5f - leg * 0.5f));
                post.size = new Vector3(leg, size.y, leg);
                post.isTrigger = true;
            }
            box.enabled = false;
            Object.Destroy(box);
        }
    }

    //地面の近くにある当たり判定（足）の真ん中（地面1枚のローカル、鉄塔の場所からのずれ）
    private Vector2 LegCenter(GameObject arch)
    {
        Transform ct = _chunk.transform;
        Vector3 pivot = ct.InverseTransformPoint(arch.transform.position);
        Vector3 sum = Vector3.zero;
        int n = 0;
        foreach (BoxCollider box in arch.GetComponentsInChildren<BoxCollider>())
        {
            if (!box.enabled) continue;
            Vector3 min, max;
            ChunkBounds(box, out min, out max);
            if (min.y - pivot.y > 3f) continue;
            sum += (min + max) * 0.5f - pivot;
            n++;
        }
        if (n == 0) return Footprint(arch).center;
        sum /= n;
        return new Vector2(sum.x, sum.z);
    }

    //足が必ず通れる道にかかっていないか（px, pz に置いたとき）
    private bool LegsClear(GameObject arch, float px, float pz)
    {
        Transform ct = _chunk.transform;
        Vector3 pivot = ct.InverseTransformPoint(arch.transform.position);
        foreach (BoxCollider box in arch.GetComponentsInChildren<BoxCollider>())
        {
            if (!box.enabled) continue;
            ChunkBounds(box, out Vector3 min, out Vector3 max);
            if (min.y - pivot.y > 3f) continue; //高い所（くぐるときに当たらない）

            float x0 = min.x - pivot.x + px;
            float x1 = max.x - pivot.x + px;
            float zA = min.z - pivot.z + pz;
            float zB = max.z - pivot.z + pz;
            float left = MinC(zA, zB) - _half - 0.2f;
            float right = MaxC(zA, zB) + _half + 0.2f;
            if (x1 > left && x0 < right) return false;
        }
        return true;
    }

    // ===============================
    // 清水 まとまり
    // 建物・車を1つ置いて、そのまわりに車・看板・木などを1〜3個よせる
    // まとまりを道のまわりにばらばらに置き、道からのはなれ方もまとまりごとに変える
    // （道のふちに物がそろわないので、どこが通り道か遠くからは分かりにくい）
    // ===============================

    private bool BuildClusters(float z0, float z1)
    {
        //まとまりの数（「地面1枚に置く数」から決める。1つのまとまりは2〜4個）。数を減らすときは 1.7 を大きくする
        int target = Mathf.Max(2, Mathf.RoundToInt(_catalog.GetCount(_s.Difficulty) * (z1 - z0) / _l / 1.7f));
        int made = 0;
        for (int t = 0; t < target * 3 && made < target; t++)
        {
            float cz = Random.Range(z0, z1);
            float cx = Random.Range(3f, _w - 3f);

            //道の上に来たら道のわきへ。どれだけはなすかは毎回ちがう
            float c = C(cz);
            if (Mathf.Abs(cx - c) < _half + 1f)
            {
                float side = cx < c ? -1f : 1f;
                cx = c + side * (_half + Random.Range(1f, 6f));
            }
            if (PlaceCluster(cx, cz, z0, z1)) made++;
        }
        return made > 0;
    }

    private bool PlaceCluster(float cx, float cz, float z0, float z1)
    {
        //まん中の物：おもに建物・乗り物（大きい物を中心にする）
        float r = Random.value;
        Role role = r < 0.55f ? Role.Building : (r < 0.9f ? Role.Vehicle : Role.Prop);
        bool placed = TryPlaceAt(role, cx, cz, z0, z1, out Rect core);
        float radius = placed ? Mathf.Max(core.width, core.height) * 0.5f : 0f;

        //まわりに物をよせる（1〜3個。清水 細い物ばかりにならないように、車・看板を多めにする）
        int extra = Random.Range(1, 4);
        for (int k = 0; k < extra * 3 && extra > 0; k++)
        {
            float angle = Random.Range(0f, Mathf.PI * 2f);
            float dist = radius + Random.Range(1.5f, 4f); //まん中の物からのきょり（小さいほど密集する）
            float v = Random.value;
            Role near = v < 0.5f ? Role.Vehicle : (v < 0.8f ? Role.Prop : Role.Small);
            if (!TryPlaceAt(near, cx + Mathf.Cos(angle) * dist, cz + Mathf.Sin(angle) * dist, z0, z1, out _)) continue;
            placed = true;
            extra--;
        }
        return placed;
    }

    /// <summary>
    /// 役割から1つ選んで、見た目の真ん中が (cx, cz) に来るように置く（道・ほかの物・地面の外にかかるなら置かない）
    /// 乗り物はだいたい道に沿った向きで少しななめ（乗り捨てられた感じ）、ほかは 90° ずつランダムな向き
    /// </summary>
    private bool TryPlaceAt(Role role, float cx, float cz, float z0, float z1, out Rect r)
    {
        r = default;
        ObstacleCatalog.Entry e = _catalog.Pick(role);
        if (e == null) return false;

        float scale = Random.Range(e.ScaleRange.x, e.ScaleRange.y);
        GameObject obj = _owner.CreateEntry(e, 0f, scale, true);

        float yaw;
        if (role == Role.Vehicle)
        {
            Rect f0 = Footprint(obj);
            yaw = (f0.width > f0.height ? 90f : 0f) + (Random.value < 0.5f ? 180f : 0f) + Random.Range(-35f, 35f);
        }
        else
        {
            yaw = 90f * Random.Range(0, 4);
        }
        SetYaw(obj, e, yaw);

        Rect fp = Footprint(obj);
        float px = cx - fp.center.x;
        float pz = cz - fp.center.y;
        r = Move(fp, px, pz);

        bool inside = r.xMin >= 0.5f && r.xMax <= _w - 0.5f
            && r.yMin >= Mathf.Max(0.5f, z0 - 2f) && r.yMax <= Mathf.Min(_l - 0.5f, z1 + 2f);
        if (!inside || !Fits(r, true))
        {
            GenerateObstacle.Discard(obj);
            return false;
        }
        Commit(obj, e, px, pz, r);
        return true;
    }

    // ===============================
    // 清水 通せんぼ
    // 建物・電車・トラックを横にすき間なくならべて、道を横切る壁を2〜3本作る
    // あいているのは必ず通れる道（とたまにもう1か所）だけ。壁ごとに抜け道の場所がずれるので、大きく曲がって抜ける
    // ===============================

    private bool BuildBarrier(float z0, float z1)
    {
        bool placed = false;
        float z = z0 + Random.Range(0f, 3f);
        for (int guard = 0; guard < 4 && z < z1 - 5f; guard++)
        {
            float depth = Mathf.Max(FillRow(-1, z, z1, ref placed), FillRow(1, z, z1, ref placed));
            //次の壁までは、曲がるための長さをあける
            z += depth > 0f ? depth + Random.Range(14f, 22f) : 5f;
        }
        return placed;
    }

    /// <summary>
    /// 必ず通れる道のふちから壁（地面のはし）まで、大きい物を横にならべる。ときどき1か所だけ抜け道をあける
    /// 返すのはいちばん奥行きのある物の奥行き（1つも置けなければ 0）
    /// </summary>
    private float FillRow(int side, float z, float zLimit, ref bool placed)
    {
        float cursor = 0f;  //次の物を置くはし
        bool first = true;
        bool gap = Random.value < 0.35f;
        float depth = 0f;
        int fails = 0;

        for (int guard = 0; guard < 12 && fails < 3; guard++)
        {
            Role role = Random.value < 0.55f ? Role.Building : Role.Vehicle;
            if (!TryMake(role, false, out GameObject obj, out Rect fp, out ObstacleCatalog.Entry e)) break;

            //長い方を横に向ける（電車やトラックで道をふさぐ）
            if (fp.height > fp.width * 1.15f)
            {
                SetYaw(obj, e, Random.value < 0.5f ? 90f : 270f);
                fp = Footprint(obj);
            }

            if (first) cursor = side < 0 ? MinC(z, z + fp.height) - _half : MaxC(z, z + fp.height) + _half;
            float room = side < 0 ? cursor : _w - cursor;
            if (room < 2.5f)
            {
                GenerateObstacle.Discard(obj);
                break;
            }

            //ときどき1か所だけ抜け道をあける（道のすぐ横はあけない）
            if (gap && !first && room > 14f)
            {
                cursor += side * Random.Range(6f, 8f);
                gap = false;
            }

            float space = Random.Range(0.1f, 0.6f);
            float px = side < 0 ? cursor - space - fp.xMax : cursor + space - fp.xMin;
            float pz = z - fp.yMin;
            Rect r = Move(fp, px, pz);

            //奥に出すぎる・壁の外にはみ出しすぎる・ほかの物とかさなるなら、別の物でやり直す
            float over = side < 0 ? -r.xMin : r.xMax - _w;
            if (r.yMax > zLimit + 2f || over > r.width * 0.45f || !Fits(r, true))
            {
                GenerateObstacle.Discard(obj);
                fails++;
                continue;
            }
            Commit(obj, e, px, pz, r);
            placed = true;
            first = false;
            depth = Mathf.Max(depth, r.height);
            cursor = side < 0 ? r.xMin : r.xMax;
        }
        return depth;
    }

    // ===============================
    // 道のはしの大きな目印（風車など）
    // ===============================

    private void PlaceEdgeLandmark(float z0, float z1)
    {
        if (z1 - z0 < 6f || z1 > _l) return;
        if (!TryMake(Role.Landmark, false, out GameObject obj, out Rect fp, out ObstacleCatalog.Entry e)) return;

        int side = Random.value < 0.5f ? -1 : 1;
        float zc = (z0 + z1) * 0.5f;
        float px = side < 0 ? 2f - fp.xMin : _w - 2f - fp.xMax;
        float pz = zc - fp.center.y;
        Rect r = Move(fp, px, pz);
        if (!Fits(r, true))
        {
            GenerateObstacle.Discard(obj);
            return;
        }
        Commit(obj, e, px, pz, r);
    }

    // ===============================
    // 共通
    // ===============================

    private float AlleyWidth()
    {
        switch (_s.Difficulty)
        {
            case GenerateObstacle.Difficulty.Easy: return 12.5f;
            case GenerateObstacle.Difficulty.Hard: return 9.8f;
            default: return 11f;
        }
    }

    //清水 道を曲げてよい量（前の曲がり角からのきょり 1m あたり）。速いと曲がりきれないので控えめ
    private float BendRate()
    {
        switch (_s.Difficulty)
        {
            case GenerateObstacle.Difficulty.Easy: return 0.22f;
            case GenerateObstacle.Difficulty.Hard: return 0.34f;
            default: return 0.28f;
        }
    }

    private float LaneWidth()
    {
        switch (_s.Difficulty)
        {
            case GenerateObstacle.Difficulty.Easy: return 10f;
            case GenerateObstacle.Difficulty.Hard: return 8.5f;
            default: return 9f;
        }
    }

    private float VehicleChance()
    {
        switch (_s.Difficulty)
        {
            case GenerateObstacle.Difficulty.Easy: return 0.3f;
            case GenerateObstacle.Difficulty.Hard: return 0.65f;
            default: return 0.5f;
        }
    }

    private float SecondAlleyChance()
    {
        switch (_s.Difficulty)
        {
            case GenerateObstacle.Difficulty.Easy: return 0.45f;
            case GenerateObstacle.Difficulty.Hard: return 0.2f;
            default: return 0.3f;
        }
    }

    private float RailChance()
    {
        return 0.35f;
    }

    //役割から1つ作って、大きさ（足元の四角）を調べる。alongZ なら長い方を前後に向ける
    private bool TryMake(Role role, bool alongZ, out GameObject obj, out Rect fp, out ObstacleCatalog.Entry entry)
    {
        obj = null;
        fp = default;
        entry = _catalog.Pick(role);
        if (entry == null) return false;

        float scale = Random.Range(entry.ScaleRange.x, entry.ScaleRange.y);
        obj = _owner.CreateEntry(entry, 0f, scale, role != Role.Decor);
        fp = Footprint(obj);

        float yaw = 0f;
        if (alongZ && fp.width > fp.height * 1.15f) yaw = 90f;
        if (Random.value < 0.5f) yaw += 180f;
        if (yaw != 0f)
        {
            SetYaw(obj, entry, yaw);
            fp = Footprint(obj);
        }
        return true;
    }

    private static void SetYaw(GameObject obj, ObstacleCatalog.Entry e, float yaw)
    {
        obj.transform.localRotation = Quaternion.Euler(0f, yaw, 0f) * e.Prefab.transform.localRotation;
    }

    private void Commit(GameObject obj, ObstacleCatalog.Entry e, float px, float pz, Rect r)
    {
        _owner.Commit(obj, px, pz, e.HeightOffset);
        _used.Add(r);
    }

    //ほかの物とかさならないか。outsideCorridor なら、必ず通れる道にもかからないか
    private bool Fits(Rect r, bool outsideCorridor)
    {
        Rect s = new Rect(r.x + 0.2f, r.y + 0.2f, Mathf.Max(0.01f, r.width - 0.4f), Mathf.Max(0.01f, r.height - 0.4f));
        foreach (Rect u in _used)
        {
            if (u.Overlaps(s)) return false;
        }
        if (!outsideCorridor) return true;

        bool left = r.xMax <= MinC(r.yMin, r.yMax) - _half;
        bool right = r.xMin >= MaxC(r.yMin, r.yMax) + _half;
        return left || right;
    }

    private static Rect Move(Rect fp, float px, float pz)
    {
        return new Rect(fp.x + px, fp.y + pz, fp.width, fp.height);
    }

    /// <summary>
    /// 見た目の足元の四角（x, z）。置いた場所（ピボット）からのずれで返す
    /// </summary>
    private Rect Footprint(GameObject obj)
    {
        Transform ct = _chunk.transform;
        Vector3 pivot = ct.InverseTransformPoint(obj.transform.position);
        Vector3 min = Vector3.positiveInfinity;
        Vector3 max = Vector3.negativeInfinity;
        bool found = false;

        foreach (MeshFilter mf in obj.GetComponentsInChildren<MeshFilter>())
        {
            if (!mf.sharedMesh) continue;
            Encapsulate(ct, mf.transform, mf.sharedMesh.bounds, ref min, ref max);
            found = true;
        }
        foreach (SkinnedMeshRenderer sr in obj.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            if (!sr.sharedMesh) continue;
            Encapsulate(ct, sr.transform, sr.sharedMesh.bounds, ref min, ref max);
            found = true;
        }
        if (!found)
        {
            foreach (BoxCollider box in obj.GetComponentsInChildren<BoxCollider>())
            {
                if (!box.enabled) continue;
                Encapsulate(ct, box.transform, new Bounds(box.center, box.size), ref min, ref max);
                found = true;
            }
        }
        if (!found) return new Rect(-1f, -1f, 2f, 2f);
        return Rect.MinMaxRect(min.x - pivot.x, min.z - pivot.z, max.x - pivot.x, max.z - pivot.z);
    }

    private void ChunkBounds(BoxCollider box, out Vector3 min, out Vector3 max)
    {
        min = Vector3.positiveInfinity;
        max = Vector3.negativeInfinity;
        Encapsulate(_chunk.transform, box.transform, new Bounds(box.center, box.size), ref min, ref max);
    }

    private static void Encapsulate(Transform chunk, Transform t, Bounds b, ref Vector3 min, ref Vector3 max)
    {
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = new Vector3(
                (i & 1) == 0 ? b.min.x : b.max.x,
                (i & 2) == 0 ? b.min.y : b.max.y,
                (i & 4) == 0 ? b.min.z : b.max.z);
            Vector3 local = chunk.InverseTransformPoint(t.TransformPoint(corner));
            min = Vector3.Min(min, local);
            max = Vector3.Max(max, local);
        }
    }
}
