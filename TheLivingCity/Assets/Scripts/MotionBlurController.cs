using UnityEngine;

// 安井
// モーションブラー処理
public class MotionBlurController : MonoBehaviour
{
    private Rigidbody Rigidboby;

    [Header("速度設定")]
    [SerializeField] private float thresholdSpeed = 160f;
    [SerializeField] private float maxSpeed = 300f;

    [Header("ブラー設定")]
    [SerializeField] private float blurMultiplier = 2.0f;

    void Start()
    {
        Player player = FindAnyObjectByType<Player>();

        if (player)
            Rigidboby = player.GetComponent<Rigidbody>();
    }

    void Update()
    {
        PlayerSpeedCheck();
    }

    /// <summary>
    /// プレイヤーの速度判定
    /// </summary>
    private void PlayerSpeedCheck()
    {
        if (!Rigidboby) return;

        // m/s → km/h
        float speedKmh = Rigidboby.linearVelocity.magnitude * 3.6f;

        // 速度からブラーの強さを計算
        float blur = Mathf.InverseLerp(
            thresholdSpeed,
            maxSpeed,
            speedKmh
        );

        // ブラーを強くする
        blur *= blurMultiplier;

        ScreenEffects.Get().SetSpeedBlur(blur);
    }
}