using System.Collections.Generic;
using UnityEngine;

public class GenerateObstacle : MonoBehaviour
{
    //本庄
    //障害物の生成

    //障害物を入れる
    [SerializeField]
    private GameObject[] obstacles;

    //つなげたい最初の障害物
    [SerializeField]
    private GameObject ConnectStartobstacle;

    //つなげる障害物
    [SerializeField]
    private GameObject[] Connectobstacle;

    [SerializeField]
    private GameObject[] TentaclesObstacles;

    [SerializeField]
    private GameObject TentaclesConnectStartobstacle;

    [SerializeField]
    private GameObject[] TentaclesConnectobstacle;

    //次からつなげるかどうか
    public bool Connect;

    //つなげる回数
    public int ContinueObstacleNumber;

    //清水 障害物を見やすくするアウトライン（QuickOutline）
    [SerializeField] private bool UseOutline = true;
    [SerializeField] private Color ObstacleOutlineColor = new Color(1f, 0.55f, 0.1f);
    [SerializeField] private float ObstacleOutlineWidth = 4f;
    [SerializeField] private Color SmallOutlineColor = new Color(1f, 0.9f, 0.35f); //細い物（HPの減りが小さい物）
    [SerializeField] private float SmallOutlineWidth = 2f;
    private static readonly Color ElectricOutlineColor = new Color(0.3f, 0.9f, 1f);

    //清水 カタログから1つずつ並べる（マッププレハブを手で組まなくてよい）
    [Header("カタログで並べる")]
    [SerializeField] private ObstacleCatalog Catalog;
    [SerializeField, Range(0f, 1f)] private float CatalogRate = 0.7f; //地面1枚ごとにカタログで並べる確率（残りは今までのマッププレハブ）

    //清水 町の並べ方（ビルの壁と路地・電柱や並木の車線・鉄塔のアーチくぐり）
    [Header("町の並べ方")]
    [SerializeField, Range(0f, 1f)] private float PatternRate = 0.75f; //カタログで並べる地面のうち、町の並べ方で組み立てる確率（残りは今まで通りばらまく）

    //清水 高速道路をどの地面でも同じ高さで一本につなぐ
    [Header("高速道路")]
    [SerializeField] private GameObject HighwayPrefab;          //カタログの地面で続ける高速道路と、終わった次の地面の「地面に下りる坂」に使う
    [SerializeField] private float HighwayDeckHeight = 18f;     //床（ぶつかる箱）の下の面の高さ。地面の一番高い所（約14）＋走る高さより上にする
    [SerializeField] private float HighwayMaxRampAngle = 20f;   //始まりと終わりの坂の角度の上限
    [SerializeField] private float HighwayYaw = 180f;           //向き（今までのマップと同じ）
    [SerializeField] private int HighwayRunMin = 3;             //上る坂の地面もふくめて、最低この枚数は高速道路を続ける
    [SerializeField] private int HighwayRunMax = 5;             //これより長くは続けない（あいだは半分の確率で続ける）

    //清水 町の並べ方で先に決めた「必ず通れる道」の終わりのx（決めていなければ null）
    public float? PlannedCorridorEnd { get; private set; }
    //清水 その道の途中の曲がり角（x が奥行き z、y が横の位置。決めていなければ null）
    public IList<Vector2> PlannedBends { get; private set; }
    //清水 この地面に高速道路（坂も）があるか
    public bool HasHighway { get; private set; }

    private GroundAutomatically _groundMesh;
    private readonly List<GameObject> _placed = new List<GameObject>();
    private readonly List<GameObject> _spawned = new List<GameObject>(); //この地面に置いた障害物（作り直すまで覚えておく）
    private Bounds _area;                      //地面1枚の広さ（ローカル）
    private float? _laneX;                     //この地面の高速道路のx
    private int _run;                          //この地面の高速道路が、始まりから何枚目か
    private readonly List<Rect> _keepOut = new List<Rect>();   //ほかの物を置かない場所（下りる坂など）
    private readonly List<Rect> _avoid = new List<Rect>();     //必ず通れる道を通さない場所（柱・低い坂）
    private StreetPatterns _streets;

    public enum Difficulty
    {
        Easy,
        Normal,
        Hard,
    }
    public Difficulty difficulty;

    public void DeleteAllObstacles()
    {
        // 削除対象のプレハブをまとめる
        List<GameObject> prefabs = new List<GameObject>();

        prefabs.AddRange(obstacles);

        if (ConnectStartobstacle != null)
            prefabs.Add(ConnectStartobstacle);

        prefabs.AddRange(Connectobstacle);

        // シーン内の全GameObjectを取得
        GameObject[] sceneObjects = FindObjectsByType<GameObject>(FindObjectsSortMode.None);

        foreach (GameObject obj in sceneObjects)
        {
            foreach (GameObject prefab in prefabs)
            {
                if (prefab == null) continue;

                // Instantiateされたオブジェクトは通常 "(Clone)" が付く
                if (obj.name == prefab.name || obj.name == prefab.name + "(Clone)")
                {
                    Destroy(obj);
                    break;
                }
            }
        }
    }

    //清水 forceCatalog：ボス戦中など、数を確実に調整したいときはマッププレハブを使わずカタログで並べる
    //清水 electricBattle：感電触手のボス戦のときだけ、触手が巻き付いた物もカタログから選ぶ
    public void Generate(Mesh mesh, int width, int length, Difficulty difficulty, float posY, bool forceCatalog = false, bool electricBattle = false)
    {
        //清水 前の地面の分をリセット
        PlannedCorridorEnd = null;
        PlannedBends = null;
        HasHighway = false;
        _laneX = null;
        _run = 0;
        _keepOut.Clear();
        _avoid.Clear();
        _area = mesh.bounds;
        if (!_groundMesh) _groundMesh = GetComponent<GroundAutomatically>();
        //清水 前の地面から高速道路が来ていたら、ここでも続けるか、ここで下りるか
        bool keepHighway = KeepHighway();

        if (obstacles == null || obstacles.Length == 0) return;

        int spawnCount = 0;

        switch (difficulty)
        {
            case Difficulty.Easy:
                spawnCount = 1;
                break;

            case Difficulty.Normal:
                spawnCount = 1;
                break;

            case Difficulty.Hard:
                spawnCount = 1;
                break;
        }

        for (int i = 0; i < spawnCount; i++)
        {
            int x = width / 2;
            int z = length / 2;

            int index = x + z * (width + 1);

            if (index >= mesh.vertices.Length) continue;

            Vector3 pos = mesh.vertices[index];

            if (!Connect)
            {
                //清水 カタログがあれば、たいていはそこから1つずつ並べる
                //難しい道はマッププレハブ（数が固定）ではなく、数を増やせるカタログで並べる
                bool useCatalog = forceCatalog || difficulty == Difficulty.Hard || Random.value < CatalogRate;

                int objNumber = Random.Range(0, obstacles.Length);
                //清水 前の地面から高速道路が来ていたら、高速道路の無いマップは使わない（坂や柱とマップの建物がかさなるので）
                //ここで下りるときは、高速道路のあるマップも使わない（マップの高速道路がそのまま続いてしまうので）
                if (!useCatalog && PrevLane().HasValue && (!keepHighway || !HighwayLane.HasHighway(obstacles[objNumber])))
                    useCatalog = Catalog != null;

                if (Catalog && useCatalog)
                {
                    //前の地面から高速道路が来ていたら、平らな高速道路を続けるか、下りる坂を置いてから並べる
                    if (keepHighway) BuildHighwayFlat();
                    else BuildHighwayExit();

                    //清水 たいていは町の並べ方で組み立てる（ボス戦中は数を調整したいので今まで通りばらまく）
                    if (!forceCatalog && Random.value < PatternRate && BuildStreet(difficulty)) continue;

                    GenerateFromCatalog(mesh, difficulty, electricBattle);
                    continue;
                }

                if (obstacles[objNumber] == ConnectStartobstacle)
                    Connect = true;

                GameObject obj = Instantiate(obstacles[objNumber], transform);

                obj.transform.localPosition = new Vector3(pos.x, 0, pos.z);
                PrepareHighway(obj);
                Place(obj);
            }
            else
            {
                GameObject obj = Instantiate(Connectobstacle[Random.Range(0, Connectobstacle.Length)], transform);

                obj.transform.localPosition = new Vector3(pos.x, 0, pos.z);
                PrepareHighway(obj);
                Place(obj);

                if (ContinueObstacleNumber == 0)
                {
                    Connect = false;
                }
            }
        }

        //清水 この地面の高速道路を覚えておく（次の地面はこれを見て続けるか終わらせるか決める）
        if (_groundMesh && _groundMesh._ground) _groundMesh._ground.SetHighwayLane(_groundMesh.chunkZ, _laneX, _run);
    }

    // ===============================
    // 清水 高速道路
    // ===============================

    //前の地面の高速道路のx（無ければ null）
    private float? PrevLane()
    {
        return PrevLane(out _);
    }

    private float? PrevLane(out int run)
    {
        run = 0;
        if (!_groundMesh || !_groundMesh._ground) return null;
        return _groundMesh._ground.TryGetHighwayLane(_groundMesh.chunkZ - 1, out float x, out run) ? x : (float?)null;
    }

    //前の地面から来ている高速道路を、この地面でも続けるか
    private bool KeepHighway()
    {
        if (!HighwayPrefab || !PrevLane(out int run).HasValue) return false;
        if (run < HighwayRunMin) return true;
        if (run >= HighwayRunMax) return false;
        return Random.value < 0.5f;
    }

    private float CorridorStart()
    {
        return _groundMesh._ground.GetCorridorStart(_groundMesh.chunkZ, _groundMesh.ChunkWidth * 0.5f);
    }

    private HighwayLane.Settings HighwaySettings()
    {
        return new HighwayLane.Settings
        {
            DeckHeight = HighwayDeckHeight,
            MaxRampAngle = HighwayMaxRampAngle,
            Yaw = HighwayYaw,
            CorridorHalf = _groundMesh ? _groundMesh.CorridorWidthSetting * 0.5f : 4.5f,
        };
    }

    //マップの中の高速道路を、同じ高さで一本につながるように並べ直す
    private void PrepareHighway(GameObject map)
    {
        if (!_groundMesh || !_groundMesh._ground) return;

        float? prev = PrevLane(out int run);
        float? lane = HighwayLane.Rebuild(_groundMesh, map.transform, prev, CorridorStart(), HighwaySettings());
        if (!lane.HasValue)
        {
            //高速道路の無いマップ（前の地面で高速道路が続いていたら、ここで下りる）
            BuildHighwayExit();
            return;
        }
        _laneX = lane;
        _run = prev.HasValue ? run + 1 : 1;
        HasHighway = true;
    }

    //前の地面から来ている高速道路を、この地面でも平らなまま続ける（カタログで並べる地面）
    private void BuildHighwayFlat()
    {
        if (HasHighway || !HighwayPrefab) return;
        float? prev = PrevLane(out int run);
        if (!prev.HasValue) return;

        GameObject root = new GameObject("HighwayLane");
        root.transform.SetParent(transform, false);
        List<Rect> posts = new List<Rect>();
        if (!HighwayLane.BuildFlat(_groundMesh, root.transform, HighwayPrefab, prev.Value, HighwaySettings(), out Rect area, posts))
        {
            Discard(root);
            return;
        }

        Place(root);
        HasHighway = true;
        _laneX = prev;
        _run = run + 1;
        //高速道路の下には何も置かない（柱のあいだを走って抜けられる）。必ず通れる道は柱をさける
        _keepOut.Add(area);
        _avoid.AddRange(posts);
    }

    //前の地面で高速道路が終わったら、この地面の始まりに「地面に下りる坂」を置く
    private void BuildHighwayExit()
    {
        if (HasHighway || !HighwayPrefab) return;
        float? prev = PrevLane();
        if (!prev.HasValue) return;

        GameObject root = new GameObject("HighwayExit");
        root.transform.SetParent(transform, false);
        if (!HighwayLane.BuildExit(_groundMesh, root.transform, HighwayPrefab, prev.Value, HighwaySettings(), out Rect area, out Rect lowArea))
        {
            Discard(root);
            return;
        }

        Place(root);
        HasHighway = true;
        _keepOut.Add(area);
        _avoid.Add(lowArea);
    }

    // ===============================
    // 清水 町の並べ方
    // ===============================

    private bool BuildStreet(Difficulty difficulty)
    {
        if (!_groundMesh || !_groundMesh._ground) return false;
        if (_streets == null) _streets = new StreetPatterns(this, _groundMesh, Catalog);

        StreetPatterns.Settings s = new StreetPatterns.Settings
        {
            CorridorWidth = _groundMesh.CorridorWidthSetting,
            CorridorDrift = _groundMesh.CorridorDriftSetting,
            CorridorMargin = _groundMesh.CorridorMarginSetting,
            Difficulty = difficulty,
        };
        float? end = _streets.Build(CorridorStart(), s, _keepOut, _avoid);
        PlannedCorridorEnd = end;
        PlannedBends = end.HasValue ? new List<Vector2>(_streets.Bends) : null;
        return end.HasValue;
    }

    /// <summary>
    /// 清水 カタログの1つを作る（場所は Commit で決める）
    /// asObstacle なら当たり判定・障害物レイヤー・HPの減りを付ける（線路などの飾りは付けない）
    /// </summary>
    public GameObject CreateEntry(ObstacleCatalog.Entry entry, float yaw, float scale, bool asObstacle)
    {
        GameObject obj = Instantiate(entry.Prefab, transform);
        obj.transform.localPosition = Vector3.zero;
        obj.transform.localRotation = Quaternion.Euler(0f, yaw, 0f) * entry.Prefab.transform.localRotation;
        obj.transform.localScale = entry.Prefab.transform.localScale * scale;
        if (asObstacle) SetupObstacle(obj, entry.DamageRate);
        return obj;
    }

    /// <summary>
    /// 清水 作った物を場所に置いて、地面の高さに合わせる
    /// </summary>
    public void Commit(GameObject obj, float localX, float localZ, float heightOffset)
    {
        obj.transform.localPosition = new Vector3(localX, heightOffset, localZ);
        Place(obj);
    }

    /// <summary>
    /// 清水 高さを自分で合わせた飾り（線路など）。作り直すときに消せるように覚えておくだけ
    /// </summary>
    public void CommitDecor(GameObject obj)
    {
        _spawned.Add(obj);
    }

    /// <summary>
    /// 清水 使わなかった物を消す（当たり判定の計算に入らないように先に見えなくする）
    /// </summary>
    public static void Discard(GameObject obj)
    {
        obj.SetActive(false);
        Destroy(obj);
    }

    //新しいモデルでもそのまま障害物になるようにする
    private static void SetupObstacle(GameObject obj, float damageRate)
    {
        ModelSlot.EnsureCollider(obj, true);
        foreach (Collider col in obj.GetComponentsInChildren<Collider>()) col.isTrigger = true;
        int obstacleLayer = LayerMask.NameToLayer("Obstacle");
        if (obstacleLayer >= 0) ModelSlot.SetLayer(obj, obstacleLayer);

        ObstacleInfo info = obj.GetComponent<ObstacleInfo>();
        if (!info) info = obj.AddComponent<ObstacleInfo>();
        info.DamageRate = damageRate;
    }

    public void TentaclesGenerate(Mesh mesh, int width, int length, int spawnCount, float posY)
    {
        if (TentaclesObstacles == null || TentaclesObstacles.Length == 0) return;

        for (int i = 0; i < spawnCount; i++)
        {
            int x = width / 2;
            int z = length / 2;

            int index = x + z * (width + 1);

            if (index >= mesh.vertices.Length) continue;

            Vector3 pos = mesh.vertices[index];

            if (!Connect)
            {
                int objNumber = Random.Range(0, TentaclesObstacles.Length);

                if (TentaclesObstacles[objNumber] == TentaclesConnectStartobstacle)
                    Connect = true;

                GameObject obj = Instantiate(TentaclesObstacles[objNumber], transform);

                obj.transform.localPosition = new Vector3(pos.x, 0, pos.z);
                Place(obj);
                ApplyOutlines();
            }
            else
            {
                GameObject obj = Instantiate(TentaclesConnectobstacle[Random.Range(0, TentaclesConnectobstacle.Length)], transform);

                obj.transform.localPosition = new Vector3(pos.x, 0, pos.z);
                Place(obj);
                ApplyOutlines();

                if (ContinueObstacleNumber == 0)
                {
                    Connect = false;
                }
            }
        }
    }

    /// <summary>
    /// 清水 カタログの障害物を、間隔をあけてランダムに並べる
    /// 当たり判定が無いモデルには自動で付け、障害物レイヤーにする
    /// </summary>
    private void GenerateFromCatalog(Mesh mesh, Difficulty difficulty, bool electricBattle)
    {
        Bounds area = mesh.bounds;
        ScatterRange(area.min.z, area.max.z, Catalog.GetCount(difficulty), electricBattle);
    }

    /// <summary>
    /// 清水 奥行き zMin〜zMax のあいだに、カタログの物を count 個ばらまく
    /// （町の並べ方の中の「ばらまき」の区間でも使う）
    /// </summary>
    public void ScatterRange(float zMin, float zMax, int count, bool electricBattle)
    {
        if (!Catalog) return;
        float minX = _area.min.x + Catalog.EdgeMargin;
        float maxX = _area.max.x - Catalog.EdgeMargin;

        List<Vector2> used = new List<Vector2>();

        for (int i = 0; i < count; i++)
        {
            ObstacleCatalog.Entry entry = Catalog.Pick(electricBattle);
            if (entry == null) return;

            //ほかの障害物と近すぎない場所を探す（下りる坂の上などはさける）
            Vector2 pos = Vector2.zero;
            bool ok = false;
            for (int t = 0; t < 10 && !ok; t++)
            {
                pos = new Vector2(Random.Range(minX, maxX), Random.Range(zMin, zMax));
                ok = !InKeepOut(pos, Catalog.MinSpacing * 0.5f);
                foreach (Vector2 u in used)
                {
                    if (!ok) break;
                    if ((u - pos).sqrMagnitude < Catalog.MinSpacing * Catalog.MinSpacing) ok = false;
                }
            }
            if (!ok) continue;
            used.Add(pos);

            float yaw = 0f;
            if (entry.YawStep > 0f)
            {
                int steps = Mathf.Max(1, Mathf.RoundToInt(360f / entry.YawStep));
                yaw = entry.YawStep * Random.Range(0, steps);
            }
            GameObject obj = CreateEntry(entry, yaw, Random.Range(entry.ScaleRange.x, entry.ScaleRange.y), true);
            Commit(obj, pos.x, pos.y, entry.HeightOffset);
        }
    }

    private bool InKeepOut(Vector2 pos, float pad)
    {
        foreach (Rect r in _keepOut)
        {
            if (pos.x > r.xMin - pad && pos.x < r.xMax + pad && pos.y > r.yMin - pad && pos.y < r.yMax + pad) return true;
        }
        return false;
    }

    /// <summary>
    /// 清水 地面に合わせて置き直す。アウトラインは ApplyOutlines でまとめて付ける
    /// </summary>
    private void Place(GameObject obj)
    {
        if (!_groundMesh) _groundMesh = GetComponent<GroundAutomatically>();
        if (_groundMesh) _groundMesh.SnapToGround(obj.transform);

        _placed.Add(obj);
        _spawned.Add(obj);
    }

    /// <summary>
    /// 清水 この地面に置いた障害物を消す
    /// </summary>
    public void DestroySpawned()
    {
        foreach (GameObject obj in _spawned)
        {
            //清水 Destroy はフレームの最後なので、先に非表示にして、すぐ後の作り直しで当たり判定に数えないようにする
            if (obj) Discard(obj);
        }
        _spawned.Clear();
    }

    /// <summary>
    /// 清水 地面を作り直すとき（子はまとめて消されるので、覚えているリストだけ空にする）
    /// </summary>
    public void ForgetSpawned()
    {
        _spawned.Clear();
    }

    /// <summary>
    /// 清水 置いた障害物のうち、当たり判定が残っている物だけにアウトラインを付ける
    /// 細い物（HPの減りが小さい物）は黄色の細い線にして区別する
    /// </summary>
    public void ApplyOutlines()
    {
        foreach (GameObject obj in _placed)
        {
            if (!obj || !UseOutline) continue;

            //カタログで置いた物（障害物1つ）か、子のないもの
            if (obj.transform.childCount == 0 || obj.GetComponent<ObstacleInfo>())
            {
                OutlineUnit(obj);
                continue;
            }

            //マッププレハブなら子が1つずつの障害物
            foreach (Transform child in obj.transform)
            {
                OutlineUnit(child.gameObject);
            }
        }
        _placed.Clear();
    }

    private void OutlineUnit(GameObject unit)
    {
        if (!HasEnabledCollider(unit)) return;

        //触手が巻き付いた物（一撃死）は水色の太い線
        if (unit.GetComponentInChildren<ElectricHazard>())
        {
            AddOutline(unit, ElectricOutlineColor, 6f);
            return;
        }

        ObstacleInfo info = unit.GetComponent<ObstacleInfo>();
        if (info && info.IsSmall) AddOutline(unit, SmallOutlineColor, SmallOutlineWidth);
        else AddOutline(unit, ObstacleOutlineColor, ObstacleOutlineWidth);
    }

    private static bool HasEnabledCollider(GameObject obj)
    {
        foreach (Collider col in obj.GetComponentsInChildren<Collider>())
        {
            if (col.enabled) return true;
        }
        return false;
    }

    public static void AddOutline(GameObject obj, Color color, float width)
    {
        Outline outline = obj.GetComponent<Outline>();
        if (!outline) outline = obj.AddComponent<Outline>();
        outline.OutlineMode = Outline.Mode.OutlineVisible;
        outline.OutlineColor = color;
        outline.OutlineWidth = width;
    }

    public bool Connectobj()
    {
        return Connect;
    }

    public void Connectend()
    {
        Connect = false;
    }
    public void ConnectStart(int Number)
    {
        Connect = true;

        ContinueObstacleNumber = Number;
    }
}
