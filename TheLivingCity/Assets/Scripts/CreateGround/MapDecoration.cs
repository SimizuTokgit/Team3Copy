using UnityEngine;
using UnityEngine.Rendering;

//清水
//道の外側に崩れた街並みを並べる飾り
//今までは道の外が何も無く、細い地面が空に浮いているように見えていた
//当たり判定は消すので、ぶつかることはない（道の端には見えない壁がある）
public class MapDecoration : MonoBehaviour
{
    [SerializeField] private float SideWidth = 90f;           //背景の地面1枚の幅
    [SerializeField, Min(1)] private int SideGroundCount = 3; //片側に並べる地面の枚数
    [SerializeField] private float SideGroundY = -0.3f;       //背景の地面の高さ

    [Header("ばらまく飾り")]
    [SerializeField] private GameObject[] DecorPrefabs;       //建物・看板・木など
    [SerializeField] private int DecorPerSide = 6;            //地面1枚・片側あたりの数
    [SerializeField] private int DecorGroundCount = 1;        //道から何枚目の地面まで置くか
    [SerializeField] private float RoadMargin = 6f;           //道のすぐ横は少し空ける
    [SerializeField] private Vector2 ScaleRange = new Vector2(1.2f, 2.8f);
    [SerializeField] private float MaxTilt = 18f;             //崩れて傾いている感じ
    [SerializeField] private float MaxSink = 3f;              //地面に沈めて崩れた感じ

    [Header("パネル（地面の外の端に1つずつ。Element 0 が道のすぐ横、最後が一番外）")]
    [SerializeField] private GameObject[] SidePanels = new GameObject[3];

    /// <summary>
    /// GroundAutomatically で作り直さない子かどうか（"Keep_" で始まる子は使い回す）
    /// </summary>
    public static bool IsPersistentChild(string name)
    {
        return name.StartsWith("Keep_");
    }

    /// <summary>
    /// 地面1枚分の飾りを置く（地面を作るたびに呼ばれる）
    /// </summary>
    public void Decorate(GroundAutomatically chunk)
    {
        float width = chunk.ChunkWidth;
        float length = chunk.ChunkLength;

        for (int i = 0; i < SideGroundCount; i++)
        {
            for (int side = -1; side <= 1; side += 2) //-1 が左、1 が右
            {
                float inner = side < 0 ? -SideWidth * i : width + SideWidth * i; //この地面の道側の端
                float outer = inner + side * SideWidth;                           //この地面の外側の端

                CreateSideGround(chunk, "Keep_Ground" + side + "_" + i, (inner + outer) * 0.5f, length);

                if (i < SidePanels.Length && SidePanels[i])
                    PlacePanel(chunk, "Keep_Panel" + side + "_" + i, SidePanels[i], outer, length, side);

                if (i < DecorGroundCount)
                {
                    float start = inner + side * (i == 0 ? RoadMargin : 0f);
                    for (int n = 0; n < DecorPerSide; n++) PlaceDecor(chunk, Random.Range(start, outer), length);
                }
            }
        }
    }

    //背景の地面（最初の1回だけ作って、あとは置き直すだけ）
    private void CreateSideGround(GroundAutomatically chunk, string name, float centerX, float length)
    {
        Transform t = chunk.transform.Find(name);
        if (!t)
        {
            t = GameObject.CreatePrimitive(PrimitiveType.Plane).transform;
            t.name = name;
            t.SetParent(chunk.transform, false);
            MakeDecor(t.gameObject);
            if (chunk.groundMaterial) t.GetComponent<MeshRenderer>().sharedMaterial = chunk.groundMaterial;
        }
        t.localPosition = new Vector3(centerX, SideGroundY, length * 0.5f);
        t.localScale = new Vector3(SideWidth / 10f, 1f, length / 10f); //Plane は 10m x 10m
    }

    //パネルを地面の外の端に立てる（大きさはプレハブのまま。最初の1回だけ作って、あとは置き直すだけ）
    private void PlacePanel(GroundAutomatically chunk, string name, GameObject prefab, float outerX, float length, int side)
    {
        Transform t = chunk.transform.Find(name);
        if (!t)
        {
            t = Instantiate(prefab, chunk.transform).transform;
            t.name = name;
            MakeDecor(t.gameObject);
            foreach (Renderer r in t.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = ShadowCastingMode.Off;
        }

        //向き：プレハブの向きのまま、長い辺が道に沿うように回す。右側は左側の反対向き
        t.localPosition = Vector3.zero;
        t.localRotation = prefab.transform.localRotation;
        Bounds b = LocalBounds(chunk.transform, t);
        float yaw = (b.size.x > b.size.z ? 90f : 0f) + (side < 0 ? 180f : 0f);
        t.localRotation = Quaternion.Euler(0f, yaw, 0f) * prefab.transform.localRotation;

        //見た目の外側の面を地面の外の端に、底を地面の高さに、前後は真ん中にそろえる
        b = LocalBounds(chunk.transform, t);
        float x = outerX - (side < 0 ? b.min.x : b.max.x);
        t.localPosition = new Vector3(x, SideGroundY - b.min.y, length * 0.5f - b.center.z);
    }

    //見た目（Renderer）全体の大きさ。地面は回転も拡大もしていないので、位置を引くだけでローカルになる
    private static Bounds LocalBounds(Transform chunk, Transform obj)
    {
        Renderer[] renderers = obj.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0) return new Bounds(obj.localPosition, Vector3.zero);

        Bounds b = renderers[0].bounds;
        foreach (Renderer r in renderers) b.Encapsulate(r.bounds);
        b.center -= chunk.position;
        return b;
    }

    //ばらまく飾り（位置・向き・傾き・大きさをランダムに）
    private void PlaceDecor(GroundAutomatically chunk, float x, float length)
    {
        if (DecorPrefabs == null || DecorPrefabs.Length == 0) return;
        GameObject prefab = DecorPrefabs[Random.Range(0, DecorPrefabs.Length)];
        if (!prefab) return;

        GameObject decor = Instantiate(prefab, chunk.transform);
        decor.name = "Decor";
        decor.transform.localPosition = new Vector3(x, SideGroundY - Random.Range(0f, MaxSink), Random.Range(0f, length));
        decor.transform.localRotation = Quaternion.Euler(Random.Range(-MaxTilt, MaxTilt), Random.Range(0f, 360f), Random.Range(-MaxTilt, MaxTilt));
        decor.transform.localScale *= Random.Range(ScaleRange.x, ScaleRange.y);
        MakeDecor(decor);
    }

    //飾りにする：当たり判定を消して、障害物として数えられないようにする
    private static void MakeDecor(GameObject obj)
    {
        foreach (Collider col in obj.GetComponentsInChildren<Collider>(true))
        {
            col.enabled = false; //Destroy はフレームの最後なので、先に切っておく
            Destroy(col);
        }
        foreach (Transform child in obj.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = 0;
    }
}