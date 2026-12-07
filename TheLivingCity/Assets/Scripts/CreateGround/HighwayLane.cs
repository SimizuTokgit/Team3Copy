using System.Collections.Generic;
using UnityEngine;

//清水
//高速道路を、どの地面でも同じ高さで一本につなぐ
//・今まではマップの中の高速道路を1本ずつ、その場所の地面の高さだけ持ち上げていたので、
//  区切りで段差やすき間ができていた（高速道路が1本しか入っていないマップもあった）
//・マップの中の高速道路を消して、地面1枚を同じ長さで区切ったところに、同じ高さで並べ直す
//  見た目がちょうどつながるように長さを少し縮めて、走る床の当たり判定はすき間ができないように少し長くする
//・高速道路が始まる地面は「地面から上る坂」、終わった次の地面は「地面に下りる坂」にする（走って乗り降りできる）
//  坂の角度は、坂の低い方のはしが地面の中にうまるように、その場所の地面の高さから決める
//・高速道路の上に乗っていた物（倒れた電車など）は、高速道路と一緒に動かす
public static class HighwayLane
{
    public struct Settings
    {
        public float DeckHeight;   //床（ぶつかる箱）の下の面の高さ（地面1枚のローカル）。地面の一番高い所より、走る高さ分は上にする
        public float MaxRampAngle; //坂の角度の上限
        public float Yaw;          //向き（今までのマップと同じ 180）
        public float CorridorHalf; //必ず通れる道の幅の半分
    }

    //高速道路1本の形（プレハブのローカル座標）
    private struct Shape
    {
        public float ZMin, ZMax;    //見た目の前後のはし
        public float DeckCenterX;   //床の真ん中のx
        public float DeckHalfWidth; //床の幅の半分
        public float DeckBottom;    //床（ぶつかる箱）の下の面の高さ
        public float SurfaceTop;    //走る床の上の面の高さ
        public float Length => ZMax - ZMin;
    }

    //坂のぶつかる床を何個に分けるか（1つの箱のままだと、まわりの計算では地面から高い所まで全部ふさいでいることになるので）
    private const int RampDeckParts = 8;
    //坂の低い方のはしで、地面の中にうまっていてほしい長さ
    private const float RampBuryLength = 12f;
    //つなぎ目で床の当たり判定を重ねる長さ（すき間で引っかからないように）
    private const float JointOverlap = 0.3f;

    /// <summary>
    /// マップの中の高速道路を並べ直す。高速道路が無いマップなら null
    /// 返すのは高速道路の真ん中のx（地面1枚のローカル）。次の地面はこのxにそろえる
    /// </summary>
    public static float? Rebuild(GroundAutomatically chunk, Transform map, float? prevLaneX, float corridorStartX, Settings s)
    {
        List<Transform> pieces = new List<Transform>();
        foreach (Transform child in map)
        {
            if (IsHighway(child)) pieces.Add(child);
        }
        if (pieces.Count == 0) return null;

        Transform ct = chunk.transform;

        //お手本は傾いていない物（坂になっている物はさける）
        Transform template = pieces[0];
        foreach (Transform p in pieces)
        {
            if (Vector3.Dot(p.up, ct.up) > 0.99f) { template = p; break; }
        }
        if (!Measure(template, out Shape shape)) return null;

        //今までの高速道路の床の場所（上に乗っている物を一緒に動かすため）
        Vector3 oldDeck = ct.InverseTransformPoint(template.TransformPoint(
            new Vector3(shape.DeckCenterX, shape.DeckBottom, (shape.ZMin + shape.ZMax) * 0.5f)));

        //前の地面から続いているなら同じx、ここから始まるなら必ず通れる道とかさならないxにする
        bool entry = !prevLaneX.HasValue;
        float laneX = prevLaneX ?? ChooseLane(chunk, oldDeck.x, corridorStartX, shape, s);

        int slots = Mathf.Max(1, Mathf.RoundToInt(chunk.ChunkLength / shape.Length));
        float slot = chunk.ChunkLength / slots;
        float ramp = entry ? RampSlope(chunk, shape, laneX, s, true) : 0f;

        List<Bounds> posts = new List<Bounds>();
        for (int i = 0; i < slots; i++)
        {
            Transform seg = Object.Instantiate(template.gameObject, map).transform;
            seg.name = "HighwayLane" + i;
            if (entry) PlaceRamp(seg, ct, shape, laneX, i * slot, (i + 1) * slot, ramp, s, true);
            else PlaceFlat(seg, ct, shape, laneX, i * slot, (i + 1) * slot, s);
            seg.gameObject.AddComponent<HighwayPiece>();
            if (!entry) AddPosts(seg, shape, posts);
        }

        //上に乗っていた物を一緒に動かす
        Vector3 move = new Vector3(laneX - oldDeck.x, s.DeckHeight - oldDeck.y, 0f);
        List<Transform> children = new List<Transform>();
        foreach (Transform child in map) children.Add(child);
        foreach (Transform child in children)
        {
            if (pieces.Contains(child) || child.GetComponent<HighwayPiece>()) continue;

            Vector3 local = ct.InverseTransformPoint(child.position);
            bool onDeck = local.y > oldDeck.y - 2f && Mathf.Abs(local.x - oldDeck.x) <= shape.DeckHalfWidth + 2f;

            if (entry)
            {
                //始まりの地面は全部が坂なので、上に乗っていた物は消す。坂とかさなる地面の物も消す
                if (onDeck || Mathf.Abs(local.x - laneX) <= shape.DeckHalfWidth + 1f) Hide(child);
                continue;
            }
            if (!onDeck)
            {
                //高速道路の場所が変わったので、柱とかさなる地面の物（建物など）は消す
                if (HitsPost(child, posts)) Hide(child);
                continue;
            }

            child.position = ct.TransformPoint(local + move);
            child.gameObject.AddComponent<HighwayPiece>();
        }

        foreach (Transform p in pieces) Hide(p);
        return laneX;
    }

    /// <summary>
    /// 高速道路の無い地面（カタログで並べる地面）で、前の地面から来ている高速道路を平らなまま続ける
    /// area：高速道路の場所（ほかの物を置かない）、posts：柱の場所（必ず通れる道を通さない）
    /// </summary>
    public static bool BuildFlat(GroundAutomatically chunk, Transform parent, GameObject prefab, float laneX, Settings s, out Rect area, List<Rect> posts)
    {
        area = default;
        Transform probe = Object.Instantiate(prefab, parent).transform;
        if (!Measure(probe, out Shape shape))
        {
            Hide(probe);
            return false;
        }

        Transform ct = chunk.transform;
        int slots = Mathf.Max(1, Mathf.RoundToInt(chunk.ChunkLength / shape.Length));
        float slot = chunk.ChunkLength / slots;
        List<Bounds> bounds = new List<Bounds>();
        for (int i = 0; i < slots; i++)
        {
            Transform seg = i == 0 ? probe : Object.Instantiate(prefab, parent).transform;
            seg.name = "HighwayLane" + i;
            PlaceFlat(seg, ct, shape, laneX, i * slot, (i + 1) * slot, s);
            seg.gameObject.AddComponent<HighwayPiece>();
            AddPosts(seg, shape, bounds);
        }

        float half = shape.DeckHalfWidth + 1f;
        area = new Rect(laneX - half, 0f, half * 2f, chunk.ChunkLength);
        foreach (Bounds b in bounds)
        {
            Vector3 min = ct.InverseTransformPoint(b.min);
            Vector3 max = ct.InverseTransformPoint(b.max);
            posts.Add(Rect.MinMaxRect(Mathf.Min(min.x, max.x), Mathf.Min(min.z, max.z), Mathf.Max(min.x, max.x), Mathf.Max(min.z, max.z)));
        }
        return true;
    }

    /// <summary>
    /// 前の地面で高速道路が終わったとき、この地面に「地面に下りる坂」を置く
    /// area：坂の場所（ほかの物を置かない）、lowArea：坂が低くて地面を走るときにぶつかる場所
    /// </summary>
    public static bool BuildExit(GroundAutomatically chunk, Transform parent, GameObject prefab, float laneX, Settings s, out Rect area, out Rect lowArea)
    {
        area = lowArea = default;
        Transform probe = Object.Instantiate(prefab, parent).transform;
        if (!Measure(probe, out Shape shape))
        {
            Hide(probe);
            return false;
        }

        int slots = Mathf.Max(1, Mathf.RoundToInt(chunk.ChunkLength / shape.Length));
        float slot = chunk.ChunkLength / slots;
        float ramp = RampSlope(chunk, shape, laneX, s, false);

        for (int i = 0; i < slots; i++)
        {
            Transform seg = i == 0 ? probe : Object.Instantiate(prefab, parent).transform;
            seg.name = "HighwayExit" + i;
            PlaceRamp(seg, chunk.transform, shape, laneX, i * slot, (i + 1) * slot, ramp, s, false);
            seg.gameObject.AddComponent<HighwayPiece>();
        }

        float half = shape.DeckHalfWidth + 1f;
        area = new Rect(laneX - half, 0f, half * 2f, chunk.ChunkLength);
        //床の下が走る高さより低くなるのは、だいたい後ろ半分
        float low = chunk.ChunkLength * 0.4f;
        lowArea = new Rect(laneX - half, low, half * 2f, chunk.ChunkLength - low);
        return true;
    }

    /// <summary>
    /// マップ（プレハブ）に高速道路が入っているか
    /// </summary>
    public static bool HasHighway(GameObject map)
    {
        if (!map) return false;
        foreach (Transform child in map.transform)
        {
            if (IsHighway(child)) return true;
        }
        return false;
    }

    //マップの子のうち高速道路のもの（名前で見分ける）
    private static bool IsHighway(Transform t)
    {
        return t.name.IndexOf("highway", System.StringComparison.OrdinalIgnoreCase) >= 0
            && t.GetComponentInChildren<BoxCollider>(true) != null;
    }

    //高速道路が始まる地面で、どこに通すか
    private static float ChooseLane(GroundAutomatically chunk, float preferredX, float corridorStartX, Shape shape, Settings s)
    {
        //床が少しだけ壁の外にはみ出すのはよい（柱は中に入る）
        float lo = shape.DeckHalfWidth - 3f;
        float hi = chunk.ChunkWidth - shape.DeckHalfWidth + 3f;
        float x = Mathf.Clamp(preferredX, lo, hi);

        //始まりの坂は地面からつながっていて通れないので、必ず通れる道からはなす
        float need = shape.DeckHalfWidth + s.CorridorHalf + 1f;
        if (Mathf.Abs(x - corridorStartX) >= need) return x;
        return (corridorStartX - lo > hi - corridorStartX) ? lo : hi;
    }

    //坂の傾き（tan）。低い方のはしの RampBuryLength 分が、床の幅のどこでも地面の中にうまるようにする
    private static float RampSlope(GroundAutomatically chunk, Shape shape, float laneX, Settings s, bool rising)
    {
        float top = s.DeckHeight + (shape.SurfaceTop - shape.DeckBottom); //走る床の上の面
        float length = chunk.ChunkLength;
        float need = 0f;
        for (float d = 0f; d <= RampBuryLength; d += 3f)
        {
            float z = rising ? d : length - d;
            float run = rising ? length - z : z; //高速道路とつながる所からのきょり
            float ground = float.MaxValue;
            for (float x = -shape.DeckHalfWidth; x <= shape.DeckHalfWidth; x += shape.DeckHalfWidth * 0.5f)
            {
                ground = Mathf.Min(ground, chunk.GetLocalHeight(laneX + x, z));
            }
            need = Mathf.Max(need, (top - ground + 0.3f) / Mathf.Max(1f, run));
        }
        return Mathf.Min(need, Mathf.Tan(s.MaxRampAngle * Mathf.Deg2Rad));
    }

    //平らな1本
    private static void PlaceFlat(Transform seg, Transform ct, Shape shape, float laneX, float z0, float z1, Settings s)
    {
        float k = (z1 - z0) / shape.Length;
        Quaternion rot = Quaternion.Euler(0f, s.Yaw, 0f);
        Vector3 scale = new Vector3(1f, 1f, k);
        Vector3 anchor = new Vector3(shape.DeckCenterX, shape.DeckBottom, (shape.ZMin + shape.ZMax) * 0.5f);
        Vector3 target = new Vector3(laneX, s.DeckHeight, (z0 + z1) * 0.5f);
        SetPose(seg, ct, target - rot * Vector3.Scale(scale, anchor), rot, scale);
        StretchDeck(seg, shape, k);
    }

    //坂の1本（z0〜z1 の上にのせる）。rising なら奥に向かって上り、地面1枚の奥のはしで平らな高速道路の高さになる
    //rising でなければ手前のはしで平らな高速道路の高さから、奥に向かって下る
    private static void PlaceRamp(Transform seg, Transform ct, Shape shape, float laneX, float z0, float z1, float slope, Settings s, bool rising)
    {
        float length = ct.GetComponent<GroundAutomatically>().ChunkLength;
        float top = s.DeckHeight + (shape.SurfaceTop - shape.DeckBottom);
        float angle = Mathf.Atan(slope);
        float k = (z1 - z0) / (shape.Length * Mathf.Cos(angle));

        Quaternion yaw = Quaternion.Euler(0f, s.Yaw, 0f);
        Quaternion rot = Quaternion.Euler((rising ? -angle : angle) * Mathf.Rad2Deg, 0f, 0f) * yaw;
        Vector3 scale = new Vector3(1f, 1f, k);

        //この1本の、奥のはし（上り）か手前のはし（下り）の走る床の上の面を、坂の線の上にのせる
        float forward = (yaw * Vector3.forward).z; //プラスならローカルの+zが進む向き
        bool farEnd = rising;
        bool useMax = farEnd ? forward > 0f : forward < 0f;
        float jointZ = farEnd ? z1 : z0;
        float jointY = rising ? top - (length - z1) * slope : top - z0 * slope;
        Vector3 anchor = new Vector3(shape.DeckCenterX, shape.SurfaceTop, useMax ? shape.ZMax : shape.ZMin);
        Vector3 target = new Vector3(laneX, jointY, jointZ);
        SetPose(seg, ct, target - rot * Vector3.Scale(scale, anchor), rot, scale);

        StretchDeck(seg, shape, k);
        SplitDeck(seg, shape);
    }

    private static void SetPose(Transform seg, Transform ct, Vector3 localPos, Quaternion localRot, Vector3 scale)
    {
        seg.SetPositionAndRotation(ct.TransformPoint(localPos), ct.rotation * localRot);
        seg.localScale = scale;
    }

    //前後に長い当たり判定（走る床・まん中の壁・ぶつかる床）を、見た目のはしより少しだけ長くする
    //長さを縮めたときに、つなぎ目にすき間ができて引っかからないように
    private static void StretchDeck(Transform seg, Shape shape, float k)
    {
        float pad = JointOverlap / Mathf.Max(0.01f, k);
        foreach (BoxCollider box in LongBoxes(seg, shape))
        {
            Vector3 a = box.transform.InverseTransformPoint(seg.TransformPoint(new Vector3(0f, 0f, shape.ZMin - pad)));
            Vector3 b = box.transform.InverseTransformPoint(seg.TransformPoint(new Vector3(0f, 0f, shape.ZMax + pad)));
            Vector3 c = box.center;
            Vector3 size = box.size;
            c.z = (a.z + b.z) * 0.5f;
            size.z = Mathf.Abs(b.z - a.z);
            box.center = c;
            box.size = size;
        }
    }

    //坂のぶつかる床を前後に分ける（走る床はそのまま）
    private static void SplitDeck(Transform seg, Shape shape)
    {
        int obstacle = LayerMask.NameToLayer("Obstacle");
        foreach (BoxCollider deck in LongBoxes(seg, shape))
        {
            if (deck.gameObject.layer != obstacle) continue;

            Vector3 c = deck.center;
            Vector3 size = deck.size;
            float step = size.z / RampDeckParts;
            for (int i = 0; i < RampDeckParts; i++)
            {
                BoxCollider box = deck.gameObject.AddComponent<BoxCollider>();
                box.center = new Vector3(c.x, c.y, c.z - size.z * 0.5f + step * (i + 0.5f));
                box.size = new Vector3(size.x, size.y, step);
                box.isTrigger = deck.isTrigger;
            }
            deck.enabled = false;
            Object.Destroy(deck);
        }
    }

    //柱と足元の当たり判定の場所（ワールド）を集める
    private static void AddPosts(Transform seg, Shape shape, List<Bounds> posts)
    {
        List<BoxCollider> longs = LongBoxes(seg, shape);
        foreach (BoxCollider box in seg.GetComponentsInChildren<BoxCollider>())
        {
            if (!box.enabled || longs.Contains(box)) continue;
            Bounds b = new Bounds(box.transform.TransformPoint(box.center), Vector3.zero);
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = box.center + Vector3.Scale(box.size * 0.5f, new Vector3(
                    (i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                b.Encapsulate(box.transform.TransformPoint(corner));
            }
            b.Expand(0.5f);
            posts.Add(b);
        }
    }

    //見た目が柱とかさなっているか（置いたばかりで当たり判定の場所はまだ古いことがあるので、見た目で調べる）
    private static bool HitsPost(Transform obj, List<Bounds> posts)
    {
        foreach (Renderer r in obj.GetComponentsInChildren<Renderer>())
        {
            Bounds b = r.bounds;
            foreach (Bounds p in posts)
            {
                if (p.Intersects(b)) return true;
            }
        }
        return false;
    }

    //前後に長い当たり判定（見た目の長さの8割以上）
    private static List<BoxCollider> LongBoxes(Transform root, Shape shape)
    {
        List<BoxCollider> list = new List<BoxCollider>();
        foreach (BoxCollider box in root.GetComponentsInChildren<BoxCollider>())
        {
            if (!box.enabled) continue;
            LocalBounds(root, box, out Vector3 min, out Vector3 max);
            if (max.z - min.z >= shape.Length * 0.8f) list.Add(box);
        }
        return list;
    }

    //高速道路1本の形を調べる（ローカル座標なので、どこに置いてあっても同じ）
    private static bool Measure(Transform root, out Shape shape)
    {
        shape = default;
        int obstacle = LayerMask.NameToLayer("Obstacle");

        //ぶつかる床：障害物レイヤーで前後にいちばん長い箱（無ければどのレイヤーでもいちばん長い箱）
        BoxCollider deck = Longest(root, b => b.gameObject.layer == obstacle, out Vector3 min, out Vector3 max);
        if (!deck) deck = Longest(root, b => true, out min, out max);
        if (!deck) return false;

        shape.DeckCenterX = (min.x + max.x) * 0.5f;
        shape.DeckHalfWidth = (max.x - min.x) * 0.5f;
        shape.DeckBottom = min.y;

        //走る床：ぶつからない（トリガーでない）箱で前後にいちばん長いもの
        BoxCollider surface = Longest(root, b => !b.isTrigger, out Vector3 sMin, out Vector3 sMax);
        shape.SurfaceTop = surface ? sMax.y : max.y;

        //前後のはしは見た目で決める（見た目が無ければ床の当たり判定）
        if (!VisualZ(root, out shape.ZMin, out shape.ZMax))
        {
            shape.ZMin = min.z;
            shape.ZMax = max.z;
        }
        return shape.Length > 1f;
    }

    private static BoxCollider Longest(Transform root, System.Predicate<BoxCollider> match, out Vector3 min, out Vector3 max)
    {
        BoxCollider best = null;
        min = max = Vector3.zero;
        float bestLength = 0f;
        foreach (BoxCollider box in root.GetComponentsInChildren<BoxCollider>())
        {
            if (!box.enabled || !match(box)) continue;
            LocalBounds(root, box, out Vector3 bMin, out Vector3 bMax);
            if (bMax.z - bMin.z > bestLength)
            {
                bestLength = bMax.z - bMin.z;
                best = box;
                min = bMin;
                max = bMax;
            }
        }
        return best;
    }

    //箱の当たり判定の範囲（root のローカル座標）
    private static void LocalBounds(Transform root, BoxCollider box, out Vector3 min, out Vector3 max)
    {
        min = Vector3.positiveInfinity;
        max = Vector3.negativeInfinity;
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = box.center + Vector3.Scale(box.size * 0.5f, new Vector3(
                (i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
            Vector3 local = root.InverseTransformPoint(box.transform.TransformPoint(corner));
            min = Vector3.Min(min, local);
            max = Vector3.Max(max, local);
        }
    }

    private static bool VisualZ(Transform root, out float zMin, out float zMax)
    {
        zMin = float.MaxValue;
        zMax = float.MinValue;
        foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>())
        {
            if (!mf.sharedMesh) continue;
            Bounds b = mf.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = new Vector3(
                    (i & 1) == 0 ? b.min.x : b.max.x,
                    (i & 2) == 0 ? b.min.y : b.max.y,
                    (i & 4) == 0 ? b.min.z : b.max.z);
                float z = root.InverseTransformPoint(mf.transform.TransformPoint(corner)).z;
                zMin = Mathf.Min(zMin, z);
                zMax = Mathf.Max(zMax, z);
            }
        }
        return zMax > zMin;
    }

    //すぐに見えなくして、当たり判定の計算にも入らないようにしてから消す
    private static void Hide(Transform t)
    {
        t.gameObject.SetActive(false);
        Object.Destroy(t.gameObject);
    }
}
