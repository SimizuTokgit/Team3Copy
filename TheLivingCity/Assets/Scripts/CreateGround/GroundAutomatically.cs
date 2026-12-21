using Unity.Jobs;
using UnityEngine;

public class GroundAutomatically : MonoBehaviour
{
    //本庄
    //地形を生成する

    // ===== 地形サイズ =====
    public int width;
    public int length;

    // 地形スケール
    public float scale = 4f;

    // ===== ノイズ設定 =====

    // 山
    public float noiseScale1 = 0.05f;
    public float height1 = 10f;

    // 中くらい
    public float noiseScale2 = 0.02f;
    public float height2 = 3;

    // 細かい
    public float noiseScale3 = 0.01f;
    public float height3 = 1f;

    // ===== 分岐用 =====
    public enum RouteType
    {
        Left,
        Right
    }
    public RouteType type;

    public GenerateObstacle.Difficulty currentDifficulty;

    // ===== その他 =====
    public Material groundMaterial;

    public int chunkX;
    public int chunkZ;

    private Mesh mesh;

    public GenerateObstacle _generateObstacle;
    public ItemGenerate _itemGenerate;
    public GeneretoGround _ground;

    //プレイヤーのスタート位置
    public Vector3 PlayerStartPos;

    private float SmallPosY;

    //清水 必ず通れる道
    [Header("必ず通れる道")]
    [SerializeField] private float CorridorWidth = 9f;   //道の幅
    [SerializeField] private float CorridorDrift = 16f;  //地面1枚で道が横にずれてよい量
    [SerializeField] private float CorridorMargin = 3f;  //壁からどれだけ離すか
    [SerializeField, Range(0f, 1f)] private float ItemOnCorridorRate = 0.35f; //アイテムを道の上に置く割合（清水 多いとアイテムの列で通り道が分かってしまうので 0.6→0.35）
    [SerializeField, Range(0f, 1f)] private float ItemInAirRate = 0.2f;      //ジャンプで取る高さに置く割合
    [SerializeField] private float MinGap = 8f;      //どの列にも必ず空ける隙間の幅
    [Header("分岐で選んだ難易度の差")]
    [SerializeField] private float EasyGapRate = 1.3f;   //やさしい道の隙間の広さ（MinGap に掛ける）
    [SerializeField] private float HardGapRate = 0.9f;   //難しい道の隙間の広さ
    [SerializeField] private float HardItemRate = 1.7f;  //難しい道のアイテムの数（倍）
    [SerializeField] private float BossGapRate = 1.5f;   //ボス戦中の隙間の広さ
    [SerializeField, Range(0f, 1f)] private float SmallDamageRate = 0.3f; //木・看板・電柱など細い物に当たったときの HP の減り（減速は同じ）
    public ChunkLayout Layout => _layout;
    private ChunkLayout _layout;

    //清水 町の並べ方（StreetPatterns）が、先に必ず通れる道を決めるときに使う
    public float CorridorWidthSetting => CorridorWidth;
    public float CorridorDriftSetting => CorridorDrift;
    public float CorridorMarginSetting => CorridorMargin;

    //清水 たまに置くジャンプ台（Highway を傾ける）
    [Header("ジャンプ台")]
    [SerializeField] private GameObject RampPrefab;
    [SerializeField, Range(0f, 1f)] private float RampChance = 0.15f;  //地面1枚あたりに置く確率
    [SerializeField] private float RampAngle = 12f;
    [SerializeField] private int RampArcItems = 4;   //飛び出した先に並べるアイテムの数
    [SerializeField] private Color RampOutlineColor = new Color(1f, 0.85f, 0.2f);

    [Header("清水 アイテム")]
    [SerializeField] private float BaseItemRate = 0.6f; //ふつうに散らばるアイテムの数（倍）。一撃死のギミックの近くに集めるので少なめ

    private void Awake()
    {
        _ground = FindAnyObjectByType<GeneretoGround>();
    }

    // ===============================
    // ルートごとの設定
    // ===============================
    public void ApplyRouteSettings(RouteType route)
    {
        //清水 ストーリーはルートを選ばないので、いつも普通の難しさ
        if (!PlayModeInfo.IsEndless)
        {
            currentDifficulty = GenerateObstacle.Difficulty.Normal;
            return;
        }

        switch (route)
        {
            case RouteType.Left: // 安全ルート
                currentDifficulty = GenerateObstacle.Difficulty.Easy;
                break;

            case RouteType.Right: // 危険
                currentDifficulty = GenerateObstacle.Difficulty.Hard;
                break;
        }
    }

    // ===============================
    // 外部から生成
    // ===============================
    public void GenerateGround(int cX, int cZ, float seedX, float seedZ, bool Instance)
    {
        chunkX = cX;
        chunkZ = cZ;

        ApplyRouteSettings(type);

        CreateMesh(seedX, seedZ, Instance);
    }

    /// <summary>
    /// メッシュ生成
    /// </summary>
    void CreateMesh(float seedX, float seedZ, bool Instance)
    {
        SmallPosY = float.PositiveInfinity;

        //清水 前に置いた障害物はこの下でまとめて消すので、覚えているリストを空にする
        if (_generateObstacle) _generateObstacle.ForgetSpawned();

        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            if (transform.GetChild(i).name == "LeftWall" || transform.GetChild(i).name == "RightWall")
                continue;

            //清水 道の外の地面は使い回す
            if (MapDecoration.IsPersistentChild(transform.GetChild(i).name))
                continue;

            //清水 Destroy はフレームの最後なので、先に非表示にして、この後の障害物チェックに数えないようにする
            transform.GetChild(i).gameObject.SetActive(false);
            Destroy(transform.GetChild(i).gameObject);
        }

        //清水 前の当たり判定の計算が残っていたら終わらせてから、メッシュを作り直す
        //（当たり判定に付けたままメッシュを書きかえると、そのたびに計算し直しになるので先に外す）
        FinishBake(false);
        MeshCollider oldCollider = GetComponent<MeshCollider>();
        if (oldCollider) oldCollider.sharedMesh = null;

        if (mesh == null)
            mesh = new Mesh();
        else
            mesh.Clear();


        //頂点数の計算
        int vertCount = (width + 1) * (length + 1);
        //頂点情報
        Vector3[] vertices = new Vector3[vertCount];
        //テクスチャ貼るのに必要
        Vector2[] uv = new Vector2[vertCount];

        //三角形情報
        int[] triangles = new int[width * length * 6];


        //頂点生成
        for (int z = 0; z <= length; z++)
        {
            for (int x = 0; x <= width; x++)
            {
                //現在の頂点
                int i = x + z * (width + 1);

                //ワールド座標の計算
                float worldX = seedX + x + chunkX * width;
                float worldZ = seedZ + z + chunkZ * length;

                //基本地形の高さ
                float baseHeight =
                    Mathf.PerlinNoise(worldX * noiseScale2, worldZ * noiseScale2) * height2 +
                    Mathf.PerlinNoise(worldX * noiseScale3, worldZ * noiseScale3) * height3;

                //山生成用ノイズ
                float mountainNoise = Mathf.PerlinNoise(worldX * noiseScale1, worldZ * noiseScale1);

                //山の高さ
                float mountainHeight = 0;

                //一定値以上なら山を生成
                if (mountainNoise > 0.25f)
                {
                    //山を滑らかに
                    float m = Mathf.InverseLerp(0.25f, 0.85f, mountainNoise);
                    mountainHeight = Mathf.SmoothStep(0f, height1, m);
                }

                //最終的な高さ
                float y = baseHeight + mountainHeight;

                //頂点座標を設定
                vertices[i] = new Vector3(x * scale, y, z * scale);
                uv[i] = new Vector2((float)x / width, (float)z / length);

                if (SmallPosY > y)
                    SmallPosY = y;
            }
        }

        int t = 0;

        //三角形の生成
        //四角形を2つの三角形に分ける
        for (int z = 0; z < length; z++)
        {
            for (int x = 0; x < width; x++)
            {
                //四角形の左下頂点
                int i = x + z * (width + 1);

                //三角形１
                //左下
                triangles[t++] = i;
                //左上
                triangles[t++] = i + width + 1;
                //右下
                triangles[t++] = i + 1;

                //三角形２
                //右下
                triangles[t++] = i + 1;
                //左上
                triangles[t++] = i + width + 1;
                //右上
                triangles[t++] = i + width + 2;
            }
        }

        //メッシュに反映
        mesh.vertices = vertices;
        _vertices = vertices; //清水 高さを調べるときに使う（mesh.vertices は呼ぶたびに配列を丸ごとコピーするので重い）
        mesh.triangles = triangles;
        mesh.uv = uv;

        //法線を自動計算
        mesh.RecalculateNormals();

        // ===== MeshFilter =====
        MeshFilter filter = GetComponent<MeshFilter>();
        if (filter == null)
            filter = gameObject.AddComponent<MeshFilter>();

        filter.sharedMesh = mesh;

        // ===== MeshRenderer =====
        MeshRenderer renderer = GetComponent<MeshRenderer>();
        if (renderer == null)
            renderer = gameObject.AddComponent<MeshRenderer>();

        //マテリアルの当てはめ
        if (groundMaterial != null)
            renderer.sharedMaterial = groundMaterial;

        // ===== MeshCollider =====
        MeshCollider collider = GetComponent<MeshCollider>();
        if (collider == null)
            collider = gameObject.AddComponent<MeshCollider>();

        //Coliderの更新
        //清水 当たり判定の形（クッキング）は重いので、先に進んだ地面は別のスレッドで計算して、できたら付ける
        //スタート地点の地面（Instance が false）はすぐに要るので、その場で付ける
        collider.cookingOptions = Cooking;
        _collider = collider;
        if (Instance)
        {
            _bakeHandle = new BakeJob { MeshId = mesh.GetInstanceID() }.Schedule();
            JobHandle.ScheduleBatchedJobs();
            _baking = true;
        }
        else
        {
            collider.sharedMesh = mesh;
        }

        //外に出ないように見えない壁を生成
        CreateSideWalls();

        //清水 行けないことが分かるように、端に半透明の壁を見せる
        BuildBoundaryWalls(vertices);

        //清水 道の外の街並み
        if (_ground != null && _ground.Decoration != null)
            _ground.Decoration.Decorate(this);

        //アイテムと障害物の生成
        if (_generateObstacle != null && Instance)
        {
            if (!_ground._isBoss)
                GenObsItem();
            //清水 ストーリーのボス戦はボスごとのギミックを置く
            else if (_ground.BossBattle != null)
            {
                //清水 ボス戦でもふつうの障害物は置く（ボスの手前は空ける）
                bool obstacles = _ground.BossBattle.AllowObstacles(this);
                if (obstacles) GenObsItem();
                bool hazards = _ground.BossBattle.SpawnHazards(this);
                //障害物もギミックも無い地面が続くとさみしいので、そのときは障害物を置く
                if (!obstacles && !hazards && !_ground.BossBattle.IsNearBoss(this)) GenObsItem();
            }
            else
                GenTentacles();
        }

        if (chunkX == 0 && chunkZ == 0)
        {
            int x = width / 2;
            int z = 1;

            int index = x + z * (width + 1);

            PlayerStartPos = mesh.vertices[index];
        }
    }

    /// <summary>
    /// アイテム、障害物生成
    /// </summary>
    public void GenObsItem()
    {
        //清水 ボス戦中はやさしい道・難しい道を選ばず、いつも普通にする（選ぶのはふつうの道だけ）
        bool inBoss = _ground != null && _ground._isBoss;
        GenerateObstacle.Difficulty difficulty = inBoss ? GenerateObstacle.Difficulty.Normal : currentDifficulty;
        //触手が巻き付いた物は、感電触手のボス戦（中ボス2）のときだけ出す
        bool electric = inBoss && _ground.BossBattle != null && _ground.BossBattle.ElectricActive;
        _generateObstacle.Generate(mesh, width, length, difficulty, SmallPosY, inBoss, electric);

        CheckScript();

        if (_generateObstacle.Connectobj())
        {
            _ground.ConnectStart();

            _ground.GroundNumberminus();
        }
        else
        {
            _generateObstacle.Connectend();
            Connectend();

            _ground.ConnectEnd();
        }

        //清水 細い障害物を飾りにして、必ず通れる道を空けてから、取れる場所にアイテムを置く
        _layout = new ChunkLayout(this);
        _layout.Collect(SmallDamageRate);
        float corridorStart = _ground.GetCorridorStart(chunkZ, ChunkWidth * 0.5f);
        //清水 町の並べ方で並べたときは、並べる前に決めた道をそのまま使う（その道をあけて並べてある）
        if (_generateObstacle.PlannedCorridorEnd.HasValue)
            _layout.ClearCorridorTo(corridorStart, _generateObstacle.PlannedCorridorEnd.Value, CorridorWidth, _generateObstacle.PlannedBends);
        else
            _layout.ClearCorridor(corridorStart, CorridorWidth, CorridorDrift, CorridorMargin);
        _ground.SetCorridorEnd(chunkZ, _layout.CorridorEndX);
        //清水 道の外も含めて、横一面ふさがっている列がないようにする（やさしい道・ボス戦は広め、難しい道は少し狭め）
        float gap = MinGap;
        if (inBoss) gap *= BossGapRate;
        else if (difficulty == GenerateObstacle.Difficulty.Easy) gap *= EasyGapRate;
        else if (difficulty == GenerateObstacle.Difficulty.Hard) gap *= HardGapRate;
        _layout.EnsureGaps(gap, 2f, 1f);
        TryPlaceRamp();
        _generateObstacle.ApplyOutlines();

        //難しい道はアイテムが多い（ごほうび）
        float itemRate = (difficulty == GenerateObstacle.Difficulty.Hard ? HardItemRate : 1f) * BaseItemRate;
        _itemGenerate.ItemGenReachable(this, _layout, ItemOnCorridorRate, ItemInAirRate, itemRate);
    }

    public void GenTentacles()
    {
        _generateObstacle.TentaclesGenerate(mesh, width, length, 1, SmallPosY);

        CheckScript();

        if (_generateObstacle.Connectobj())
        {
            _ground.ConnectStart();

            _ground.GroundNumberminus();
        }
        else
        {
            _generateObstacle.Connectend();
            Connectend();

            _ground.ConnectEnd();
        }
    }

    /// <summary>
    /// アイテムの出現率リセット
    /// </summary>
    public void ItemRateReset()
    {
        _itemGenerate.ResetAllWeight();
    }

    /// <summary>
    /// アイテムの出現率変更
    /// </summary>
    public void ItemRateChange(string ItemName,int ItemRate)
    {
        _itemGenerate.SetItemWeight(ItemName, ItemRate);
    }

    public void Connectend()
    {
        CheckScript();

        _generateObstacle.Connectend();
    }

    public void ConnectStart()
    {
        CheckScript();

        _generateObstacle.ConnectStart(_ground.SameGroundCount);
    }

    /// <summary>
    /// 清水 この地面に置いた障害物とアイテムを消す（ジャンプ台のまわりを空けるときなど）
    /// </summary>
    public void ClearObstaclesAndItems()
    {
        if (_generateObstacle) _generateObstacle.DestroySpawned();
        foreach (Item item in GetComponentsInChildren<Item>())
        {
            Destroy(item.gameObject);
        }
        //たまに置くジャンプ台も（作り直したときに2つにならないように）
        foreach (BossRamp ramp in GetComponentsInChildren<BossRamp>())
        {
            Destroy(ramp.gameObject);
        }
    }

    //清水 チャンクの大きさ（ローカル座標）
    public float ChunkWidth => width * scale;
    public float ChunkLength => length * scale;

    /// <summary>
    /// チャンク内のローカル座標から地面の高さを返す
    /// </summary>
    public float GetLocalHeight(float localX, float localZ)
    {
        if (_vertices == null || _vertices.Length == 0) return 0f;

        //清水 まわりの4つの頂点からなめらかに求める（一番近い頂点だけだと、坂で1m近くずれていた）
        float fx = Mathf.Clamp(localX / scale, 0f, width);
        float fz = Mathf.Clamp(localZ / scale, 0f, length);
        int x0 = Mathf.Min(Mathf.FloorToInt(fx), width - 1);
        int z0 = Mathf.Min(Mathf.FloorToInt(fz), length - 1);
        float tx = fx - x0;
        float tz = fz - z0;
        int row = width + 1;
        float h00 = _vertices[x0 + z0 * row].y;
        float h10 = _vertices[x0 + 1 + z0 * row].y;
        float h01 = _vertices[x0 + (z0 + 1) * row].y;
        float h11 = _vertices[x0 + 1 + (z0 + 1) * row].y;
        return Mathf.Lerp(Mathf.Lerp(h00, h10, tx), Mathf.Lerp(h01, h11, tx), tz);
    }

    private Vector3[] _vertices;

    //清水 地面の当たり判定を別のスレッドで作る
    private const MeshColliderCookingOptions Cooking =
        MeshColliderCookingOptions.CookForFasterSimulation | MeshColliderCookingOptions.UseFastMidphase; //格子の地面なので頂点の掃除はいらない

    private struct BakeJob : IJob
    {
        public int MeshId;
        public void Execute()
        {
            Physics.BakeMesh(MeshId, false, Cooking);
        }
    }

    private JobHandle _bakeHandle;
    private bool _baking;
    private MeshCollider _collider;

    private void LateUpdate()
    {
        //計算が終わっていたら当たり判定に付ける（同じ設定で計算済みなので、ここでは重くない）
        if (_baking && _bakeHandle.IsCompleted) FinishBake(true);
    }

    private void OnDisable()
    {
        FinishBake(false);
    }

    private void FinishBake(bool attach)
    {
        if (!_baking) return;
        _bakeHandle.Complete();
        _baking = false;
        if (attach && _collider && mesh) _collider.sharedMesh = mesh;
    }

    /// <summary>
    /// 清水 置いた障害物を地面の高さに合わせる
    /// 今までは高さ0に置いていたので、山の中に埋まった見えない障害物に当たっていた
    /// 子がいれば子ごとに、その場所の地面の高さだけ持ち上げる
    /// </summary>
    public void SnapToGround(Transform obj)
    {
        //清水 つなぎ直した高速道路（とその上の物）は、どの地面でも同じ高さにそろえてあるので動かさない
        if (obj.GetComponent<HighwayPiece>()) return;

        //子がない物と、カタログで置いた障害物1つ（ObstacleInfo 付き）はそのまま
        if (obj.childCount == 0 || obj.GetComponent<ObstacleInfo>())
        {
            SnapOne(obj);
            return;
        }

        foreach (Transform child in obj)
        {
            if (child.GetComponent<HighwayPiece>()) continue;
            SnapOne(child);
        }
    }

    private void SnapOne(Transform t)
    {
        Vector3 local = transform.InverseTransformPoint(t.position);
        t.position += transform.up * GetLocalHeight(local.x, local.z);
    }

    //清水 たまに、必ず通れる道の上にジャンプ台を置く（まわりの障害物はどける）
    private void TryPlaceRamp()
    {
        if (!RampPrefab || Random.value >= RampChance) return;
        //清水 高速道路がある地面には置かない（まわりをどけるときに高速道路をどけられないので）
        if (_generateObstacle && _generateObstacle.HasHighway) return;

        const float rampWidth = 18f;
        const float rampLength = 50f;
        float length = rampLength * Mathf.Cos(RampAngle * Mathf.Deg2Rad);

        float startZ = Random.Range(ChunkLength * 0.08f, ChunkLength - length - ChunkLength * 0.08f);
        if (startZ < 0f) return;

        //道の真ん中に合わせる（壁にはみ出さないように）
        float half = rampWidth * 0.5f + 1f;
        float x = Mathf.Clamp(_layout.CorridorX(startZ + length * 0.5f), half, ChunkWidth - half);

        //ジャンプ台の下と、飛び出した先を少し空ける
        _layout.ClearArea(new Rect(x - half, startZ - 2f, half * 2f, length + 20f));

        float startY = GetLocalHeight(x, startZ);
        Vector3 start = transform.TransformPoint(new Vector3(x, startY, startZ));
        BossRamp ramp = BossRamp.Create(RampPrefab, start, RampAngle, null, RampOutlineColor);
        ramp.transform.SetParent(transform, true);

        //飛び出した先の軌道に沿ってアイテムを並べる（ごほうび）
        Vector3 top = new Vector3(x, startY + rampLength * Mathf.Sin(RampAngle * Mathf.Deg2Rad), startZ + length);
        _itemGenerate.SpawnArc(top, RampArcItems);
    }

    //清水 左右の端に、地形に沿った半透明の壁を作る
    private void BuildBoundaryWalls(Vector3[] vertices)
    {
        float[] left = new float[length + 1];
        float[] right = new float[length + 1];
        for (int z = 0; z <= length; z++)
        {
            left[z] = vertices[z * (width + 1)].y;
            right[z] = vertices[width + z * (width + 1)].y;
        }

        BoundaryWallVisual.Build(transform, "Keep_WallVisualL", 0f, left, scale);
        BoundaryWallVisual.Build(transform, "Keep_WallVisualR", width * scale, right, scale);
    }

    private void CheckScript()
    {
        if (_ground == null)
            _ground = FindAnyObjectByType<GeneretoGround>();
    }

    private void CreateWall(string name, Vector3 center, Vector3 size)
    {
        Transform wall = transform.Find(name);

        GameObject obj;

        if (wall == null)
        {
            obj = new GameObject(name);
            obj.transform.parent = transform;
        }
        else
        {
            obj = wall.gameObject;
        }

        obj.transform.localPosition = center;

        BoxCollider col = obj.GetComponent<BoxCollider>();

        if (col == null)
            col = obj.AddComponent<BoxCollider>();

        col.size = size;
    }

    private void CreateSideWalls()
    {
        float wallHeight = 100f;
        float wallThickness = 5f;

        float mapWidth = width * scale;
        float mapLength = length * scale;

        //左壁
        CreateWall("LeftWall",
            new Vector3(-wallThickness * 0.5f, wallHeight * 0.5f, mapLength * 0.5f),
            new Vector3(wallThickness, wallHeight, mapLength));

        //右壁
        CreateWall("RightWall",
            new Vector3(mapWidth + wallThickness * 0.5f, wallHeight * 0.5f, mapLength * 0.5f),
            new Vector3(wallThickness, wallHeight, mapLength));
    }
}
