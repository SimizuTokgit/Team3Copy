using UnityEngine;
using UnityEngine.Rendering;

//清水
//道の外側に崩れた街並みを並べる飾り
//今までは道の外が何も無く、細い地面が空に浮いているように見えていた
//当たり判定は消すので、ぶつかることはない（道の端には見えない壁がある）
public class MapDecoration : MonoBehaviour
{
    [SerializeField] private GameObject[] DecorPrefabs;    //建物・看板・木など
    [SerializeField] private float SideWidth = 90f;         //道の外にどれだけ広げるか
    [SerializeField] private float RoadMargin = 6f;         //道のすぐ横は少し空ける
    [SerializeField] private int DecorPerSide = 6;          //地面1枚・片側あたりの数
    [SerializeField] private Vector2 ScaleRange = new Vector2(1.2f, 2.8f);
    [SerializeField] private float MaxTilt = 18f;           //崩れて傾いている感じ
    [SerializeField] private float MaxSink = 3f;            //地面に沈めて崩れた感じ
    [SerializeField] private float SideGroundY = -0.3f;     //外側の地面の高さ
    [SerializeField, Min(1)] private int SideGroundCount = 3; //清水 片側に並べる地面の枚数（道から外へ SideWidth ずつ並べる）

    //清水 外側の地面ほど透明にして、空になじませる（道のすぐ横の1枚目はそのまま）
    [Header("外側の地面を透明にする")]
    [SerializeField] private bool FadeOutside = true;
    [SerializeField, Range(0f, 1f)] private float OuterAlpha = 0.15f; //一番外の地面の不透明度（1 で透明にしない、0 で見えない）

    private Material _fadeSource;   //透明版を作った元のマテリアル
    private Material[] _fadeMaterials; //i 枚目用の透明なマテリアル（全部の地面で使い回す）

    //"Keep_" で始まる子は GroundAutomatically が作り直さずに使い回す
    private const string SideGroundLeft = "Keep_SideGroundL";
    private const string SideGroundRight = "Keep_SideGroundR";

    /// <summary>
    /// GroundAutomatically で作り直さない子かどうか
    /// </summary>
    public static bool IsPersistentChild(string name)
    {
        return name.StartsWith("Keep_");
    }

    /// <summary>
    /// 地面1枚分の飾りを置く（地面を作るたびに呼ばれる。古い飾りは GroundAutomatically が消す）
    /// </summary>
    public void Decorate(GroundAutomatically chunk)
    {
        float width = chunk.ChunkWidth;
        float length = chunk.ChunkLength;

        //清水 片側に SideGroundCount 枚、道から外へ向かって並べる（模様が引き伸ばされないように1枚ずつ分ける）
        for (int i = 0; i < SideGroundCount; i++)
        {
            float offset = SideWidth * (i + 0.5f); //i 枚目の真ん中までの距離
            Material material = GetSideMaterial(chunk.groundMaterial, i);
            CreateSideGround(chunk, SideGroundLeft + i, -offset, length, material);
            CreateSideGround(chunk, SideGroundRight + i, width + offset, length, material);
        }

        if (DecorPrefabs == null || DecorPrefabs.Length == 0) return;

        for (int i = 0; i < DecorPerSide; i++)
        {
            PlaceDecor(chunk, Random.Range(-SideWidth, -RoadMargin), length);
            PlaceDecor(chunk, Random.Range(width + RoadMargin, width + SideWidth), length);
        }
    }

    private void CreateSideGround(GroundAutomatically chunk, string name, float centerX, float length, Material material)
    {
        Transform t = chunk.transform.Find(name);
        if (!t)
        {
            GameObject plane = GameObject.CreatePrimitive(PrimitiveType.Plane);
            plane.name = name;
            Destroy(plane.GetComponent<Collider>());
            plane.transform.SetParent(chunk.transform, false);

            t = plane.transform;
        }

        //清水 使い回すときも、毎回マテリアルを入れ直す（Inspector で透明度を変えてもすぐ反映されるように）
        MeshRenderer renderer = t.GetComponent<MeshRenderer>();
        if (renderer && material) renderer.sharedMaterial = material;

        //Plane は 10m x 10m
        t.localPosition = new Vector3(centerX, SideGroundY, length * 0.5f);
        t.localScale = new Vector3(SideWidth / 10f, 1f, length / 10f);
    }

    /// <summary>
    /// 清水 i 枚目（0 が道のすぐ横）の地面のマテリアル。外に行くほど透明にする
    /// </summary>
    private Material GetSideMaterial(Material source, int index)
    {
        if (!source || !FadeOutside || index == 0 || SideGroundCount <= 1) return source;

        //元のマテリアルか枚数が変わったら作り直す
        if (_fadeSource != source || _fadeMaterials == null || _fadeMaterials.Length != SideGroundCount)
        {
            ClearFadeMaterials();
            _fadeSource = source;
            _fadeMaterials = new Material[SideGroundCount];
        }

        //1枚目は 1、一番外は OuterAlpha。そのあいだは同じ割合で薄くする
        float alpha = Mathf.Lerp(1f, OuterAlpha, index / (SideGroundCount - 1f));
        Material m = _fadeMaterials[index];
        if (!m)
        {
            m = MakeTransparent(source);
            _fadeMaterials[index] = m;
        }
        Color c = m.color;
        c.a = alpha;
        m.color = c;
        return m;
    }

    /// <summary>
    /// 清水 元のマテリアルの見た目（模様・色・凹凸）のまま、透明にできる URP の Lit マテリアルを作る
    /// </summary>
    private static Material MakeTransparent(Material source)
    {
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        Material m;
        if (lit)
        {
            m = new Material(lit);
            m.mainTexture = source.mainTexture;
            m.mainTextureScale = source.mainTextureScale;
            m.mainTextureOffset = source.mainTextureOffset;
            m.color = source.color;
            if (source.HasProperty("_BumpMap") && source.GetTexture("_BumpMap"))
            {
                m.SetTexture("_BumpMap", source.GetTexture("_BumpMap"));
                m.EnableKeyword("_NORMALMAP");
            }
        }
        else
        {
            m = new Material(source);
        }
        m.name = source.name + "_Fade";

        //URP の Lit を「Transparent（透明）」にする設定
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 0f);
        m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
        m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_ZWrite", 0f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = (int)RenderQueue.Transparent;
        return m;
    }

    private void ClearFadeMaterials()
    {
        if (_fadeMaterials == null) return;
        foreach (Material m in _fadeMaterials)
        {
            if (m) Destroy(m);
        }
        _fadeMaterials = null;
    }

    private void OnDestroy()
    {
        ClearFadeMaterials();
    }

    private void PlaceDecor(GroundAutomatically chunk, float x, float length)
    {
        GameObject prefab = DecorPrefabs[Random.Range(0, DecorPrefabs.Length)];
        if (!prefab) return;

        GameObject decor = Instantiate(prefab, chunk.transform);
        decor.name = "Decor";

        float z = Random.Range(0f, length);
        decor.transform.localPosition = new Vector3(x, SideGroundY - Random.Range(0f, MaxSink), z);
        decor.transform.localRotation = Quaternion.Euler(Random.Range(-MaxTilt, MaxTilt), Random.Range(0f, 360f), Random.Range(-MaxTilt, MaxTilt));
        decor.transform.localScale *= Random.Range(ScaleRange.x, ScaleRange.y);

        //飾りなので当たり判定は消す
        foreach (Collider col in decor.GetComponentsInChildren<Collider>(true))
        {
            Destroy(col);
        }
        foreach (Transform child in decor.GetComponentsInChildren<Transform>(true))
        {
            child.gameObject.layer = 0;
        }
    }
}
