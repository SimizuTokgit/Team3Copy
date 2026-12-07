using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

//清水
//プレイ中に出す追加のUI（何が起きたかを文字で知らせる）
//・画面中央のバナー（CHECKPOINT / WARNING / HIT など）
//・アイテムを取ったときのポップアップ
//・右上の情報（次のボスまでの距離、エンドレスの走行距離とベスト）
//・ボスのHPバー
//・電車が来る方向の警告
//・画面フラッシュ
//シーンに置かなくても GameHUD.Get() で勝手にできる
//日本語フォントが TMP に無いので表示は英語
//数字は NumberImage の画像で出す（画像セットは Resources/HUDNumberFont。無ければ文字で出す）
public class GameHUD : MonoBehaviour
{
    public static GameHUD Instance { get; private set; }

    public static GameHUD Get()
    {
        if (!Instance) new GameObject("GameHUD").AddComponent<GameHUD>();
        return Instance;
    }

    //色
    public static readonly Color Good = new Color(0.4f, 1f, 0.5f);
    public static readonly Color Danger = new Color(1f, 0.25f, 0.2f);
    public static readonly Color Gold = new Color(1f, 0.85f, 0.3f);

    private RectTransform _root;
    private NumberFont _font;
    private TextMeshProUGUI _banner;
    private NumberRow _bannerRow;    //バナーの下の数字（TIME +15 など）
    private NumberRow _infoDistance; //エンドレスの走行距離
    private NumberRow _infoBest;     //エンドレスのベスト
    private NumberRow _bossRow;      //「NEXT BOSS ◯m」
    private TextMeshProUGUI _warnLeft;
    private TextMeshProUGUI _warnRight;
    private Image _flash;

    private GameObject _bossBar;
    private TextMeshProUGUI _bossName;
    private RectTransform _bossFill;
    private Image _bossFillImage;
    private float _bossFillTarget = 1f;
    private bool _bossBarIsHp = false; //false のときは「次のボスまで」のゲージ
    private static readonly Color ApproachColor = new Color(0.3f, 0.75f, 1f);

    private Coroutine _bannerCoroutine;
    private Coroutine _flashCoroutine;
    private float _warnLeftTime;
    private float _warnRightTime;

    private Transform _player;
    private GameManager _gameManager;
    private BossBattleManager _bossBattle;
    private float _startZ;
    private bool _isStarted = false;
    private int _popupCount = 0;

    private void Awake()
    {
        if (Instance && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        BuildCanvas();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Start()
    {
        Player player = FindAnyObjectByType<Player>();
        if (player) _player = player.transform;
        _gameManager = FindAnyObjectByType<GameManager>();
        _bossBattle = FindAnyObjectByType<BossBattleManager>();
    }

    private void BuildCanvas()
    {
        Canvas canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50;

        CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;

        _root = (RectTransform)transform;
        _font = Resources.Load<NumberFont>("HUDNumberFont");

        //フラッシュ（いちばん後ろ）
        _flash = CreateImage("Flash", _root, new Color(1, 1, 1, 0));
        Stretch(_flash.rectTransform);
        _flash.raycastTarget = false;

        //中央バナー
        _banner = CreateText("Banner", _root, 110, TextAlignmentOptions.Center);
        SetRect(_banner.rectTransform, new Vector2(0.5f, 0.62f), new Vector2(1600, 300));
        _bannerRow = CreateRow("BannerNumbers", _banner.rectTransform, 96f, 64f, 0.5f);
        _banner.gameObject.SetActive(false);

        //右上の情報（エンドレス）
        _infoDistance = CreateRow("InfoDistance", _root, 72f, 48f, 1f);
        SetRect((RectTransform)_infoDistance.transform, new Vector2(1f, 1f), Vector2.zero, new Vector2(0.5f, 0.5f), new Vector2(-40, -180));
        _infoBest = CreateRow("InfoBest", _root, 44f, 32f, 1f);
        SetRect((RectTransform)_infoBest.transform, new Vector2(1f, 1f), Vector2.zero, new Vector2(0.5f, 0.5f), new Vector2(-40, -240));
        _infoDistance.gameObject.SetActive(false);
        _infoBest.gameObject.SetActive(false);

        //電車の警告
        _warnLeft = CreateText("WarnLeft", _root, 70, TextAlignmentOptions.Left);
        SetRect(_warnLeft.rectTransform, new Vector2(0f, 0.5f), new Vector2(600, 150), new Vector2(0f, 0.5f), new Vector2(40, 0));
        _warnLeft.color = Danger;
        _warnLeft.text = "<< TRAIN!";
        _warnLeft.gameObject.SetActive(false);

        _warnRight = CreateText("WarnRight", _root, 70, TextAlignmentOptions.Right);
        SetRect(_warnRight.rectTransform, new Vector2(1f, 0.5f), new Vector2(600, 150), new Vector2(1f, 0.5f), new Vector2(-40, 0));
        _warnRight.color = Danger;
        _warnRight.text = "TRAIN! >>";
        _warnRight.gameObject.SetActive(false);

        //ボスHPバー
        _bossBar = new GameObject("BossBar", typeof(RectTransform));
        RectTransform barRect = (RectTransform)_bossBar.transform;
        barRect.SetParent(_root, false);
        SetRect(barRect, new Vector2(0.5f, 1f), new Vector2(900, 90), new Vector2(0.5f, 1f), new Vector2(0, -40));

        _bossName = CreateText("BossName", barRect, 38, TextAlignmentOptions.Bottom);
        SetRect(_bossName.rectTransform, new Vector2(0.5f, 1f), new Vector2(900, 50), new Vector2(0.5f, 1f), Vector2.zero);

        _bossRow = CreateRow("NextBoss", barRect, 46f, 34f, 0.5f);
        SetRect((RectTransform)_bossRow.transform, new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0.5f, 0.5f), new Vector2(0, -24));
        _bossRow.gameObject.SetActive(false);

        Image back = CreateImage("Back", barRect, new Color(0, 0, 0, 0.6f));
        SetRect(back.rectTransform, new Vector2(0.5f, 0f), new Vector2(900, 30), new Vector2(0.5f, 0f), Vector2.zero);

        Image fill = CreateImage("Fill", back.rectTransform, Danger);
        _bossFillImage = fill;
        _bossFill = fill.rectTransform;
        _bossFill.anchorMin = new Vector2(0, 0);
        _bossFill.anchorMax = new Vector2(1, 1);
        _bossFill.offsetMin = new Vector2(4, 4);
        _bossFill.offsetMax = new Vector2(-4, -4);

        _bossBar.SetActive(false);
    }

    private void Update()
    {
        UpdateInfo();

        //ボスHPバーを滑らかに減らす
        if (_bossBar.activeSelf)
        {
            Vector2 max = _bossFill.anchorMax;
            max.x = Mathf.MoveTowards(max.x, _bossFillTarget, Time.unscaledDeltaTime * 1.5f);
            _bossFill.anchorMax = max;
        }

        //電車の警告を点滅
        UpdateWarn(_warnLeft, ref _warnLeftTime);
        UpdateWarn(_warnRight, ref _warnRightTime);
    }

    private void UpdateInfo()
    {
        if (!_player || !_gameManager) return;

        //ストーリーは右上を使わず、上のバーで「次のボスまで」と「ボスのHP」を切り替える
        if (_bossBattle)
        {
            if (_bossBattle.InBattle) return;
        }

        if (_gameManager._currentState != GameManager.GameState.Playing) return;

        if (!_isStarted)
        {
            _isStarted = true;
            _startZ = _player.position.z;
        }

        if (_bossBattle)
        {
            if (_bossBattle.BossNumber <= _bossBattle.BossCount)
                ShowApproach(_bossBattle.DistanceToNextBoss, _bossBattle.CurrentRunDistance, _bossBattle.BossNumber, _bossBattle.BossCount);
        }
        else
        {
            float distance = Mathf.Max(0f, _player.position.z - _startZ);
            float best = PlayerPrefs.GetFloat(PlayModeInfo.HighScoreKey, 0f);
            _infoDistance.gameObject.SetActive(true);
            _infoBest.gameObject.SetActive(true);
            _infoDistance.Set(Mathf.FloorToInt(distance), "m");
            _infoBest.Set("BEST ", Mathf.FloorToInt(best));
        }
    }

    private void UpdateWarn(TextMeshProUGUI text, ref float time)
    {
        if (time <= 0f)
        {
            if (text.gameObject.activeSelf) text.gameObject.SetActive(false);
            return;
        }

        time -= Time.unscaledDeltaTime;
        if (!text.gameObject.activeSelf) text.gameObject.SetActive(true);
        text.alpha = Mathf.PingPong(Time.unscaledTime * 6f, 1f) > 0.3f ? 1f : 0.2f;
    }

    // ===============================
    // 外から呼ぶ
    // ===============================

    /// <summary>
    /// 画面中央に大きく出す
    /// numbers に文字（string）と数字（int）を並べると、見出しの下に数字画像で出す
    ///   例）Banner("CHECKPOINT!", GameHUD.Good, 1.8f, "TIME +", 15, "  HP +", 30)
    /// 見出しを空にすると数字だけを真ん中に出す（カウントダウンなど）
    /// </summary>
    public void Banner(string message, Color color, float duration = 1.6f, params object[] numbers)
    {
        if (_bannerCoroutine != null) StopCoroutine(_bannerCoroutine);
        _bannerCoroutine = StartCoroutine(BannerRoutine(message, color, duration, numbers));
    }

    private IEnumerator BannerRoutine(string message, Color color, float duration, object[] numbers)
    {
        _banner.gameObject.SetActive(true);
        _banner.text = message;
        _banner.color = color;

        bool hasNumbers = numbers != null && numbers.Length > 0;
        _bannerRow.gameObject.SetActive(hasNumbers);
        if (hasNumbers)
        {
            ((RectTransform)_bannerRow.transform).anchoredPosition = new Vector2(0f, string.IsNullOrEmpty(message) ? 0f : -110f);
            _bannerRow.SetColor(color);
            _bannerRow.Set(numbers);
        }

        float t = 0f;
        while (t < duration)
        {
            t += Time.unscaledDeltaTime;

            //最初にドンと大きく出て、最後にふっと消える
            float pop = Mathf.Clamp01(t / 0.15f);
            _banner.transform.localScale = Vector3.one * Mathf.Lerp(1.6f, 1f, EaseOut(pop));
            float alpha = Mathf.Clamp01((duration - t) / 0.3f);
            _banner.alpha = alpha;
            if (hasNumbers) _bannerRow.SetColor(new Color(color.r, color.g, color.b, alpha));
            yield return null;
        }

        _banner.gameObject.SetActive(false);
        _bannerCoroutine = null;
    }

    /// <summary>
    /// numbers に数字（int）を入れると、文字の後ろに数字画像で並べる
    ///   例）Popup("MAX SPEED UP!", color, 45)
    /// </summary>
    public void Popup(string message, Color color, params object[] numbers)
    {
        StartCoroutine(PopupRoutine(message, color, numbers, _popupCount++ % 3));
    }

    private IEnumerator PopupRoutine(string message, Color color, object[] numbers, int slot)
    {
        NumberRow row = CreateRow("Popup", _root, 60f, 56f, 0.5f);
        RectTransform rect = (RectTransform)row.transform;
        Vector2 basePos = new Vector2(0, -60 - slot * 70);
        SetRect(rect, new Vector2(0.5f, 0.45f), Vector2.zero, new Vector2(0.5f, 0.5f), basePos);

        List<object> parts = new List<object> { message };
        if (numbers != null && numbers.Length > 0)
        {
            parts.Add(" ");
            parts.AddRange(numbers);
        }
        row.SetColor(color);
        row.Set(parts.ToArray());

        const float duration = 1.2f;
        float t = 0f;
        while (t < duration)
        {
            t += Time.unscaledDeltaTime;
            rect.anchoredPosition = basePos + Vector2.up * (EaseOut(Mathf.Clamp01(t / duration)) * 80f);
            rect.localScale = Vector3.one * Mathf.Lerp(1.4f, 1f, EaseOut(Mathf.Clamp01(t / 0.12f)));
            row.SetColor(new Color(color.r, color.g, color.b, Mathf.Clamp01((duration - t) / 0.35f)));
            yield return null;
        }

        Destroy(row.gameObject);
    }

    //柴田
    /// <summary>
    /// アイテム取得時のポップアップ
    /// </summary>
    [Header("出現範囲 (親からの相対座標)")]
    [SerializeField] private Vector2 spawnAreaMin = new Vector2(-100f, -50f);
    [SerializeField] private Vector2 spawnAreaMax = new Vector2(100f, 50f);

    [Header("アニメーション")]
    [SerializeField] private float riseDistance = 150f; // 上昇する距離
    [SerializeField] private float duration = 1.0f;     // 所要時間(秒)

    public void ItemPopup(GameObject itemImage)
    {
        GameObject popupImage = Instantiate(itemImage, this.transform);
        RectTransform rect = popupImage.GetComponent<RectTransform>();

        // 範囲内のランダムな位置に配置
        Vector2 startPos = new Vector2(
            Random.Range(spawnAreaMin.x, spawnAreaMax.x),
            Random.Range(spawnAreaMin.y, spawnAreaMax.y));
        rect.anchoredPosition = startPos;

        StartCoroutine(RiseAndDestroy(popupImage, rect, startPos));
    }

    private IEnumerator RiseAndDestroy(GameObject obj, RectTransform rect, Vector2 startPos)
    {
        Vector2 endPos = startPos + Vector2.up * riseDistance;

        // フェードアウト用(なければ追加)
        Image popupImage = obj.GetComponent<Image>();

        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);

            rect.anchoredPosition = Vector2.Lerp(startPos, endPos, t);
            popupImage.color = new Color(1,1,1,1f-t); // だんだん透明に

            yield return null;
        }

        Destroy(obj);
    }

    /// <summary>
    /// 画面全体を一瞬光らせる
    /// </summary>
    public void Flash(Color color, float duration = 0.25f)
    {
        if (_flashCoroutine != null) StopCoroutine(_flashCoroutine);
        _flashCoroutine = StartCoroutine(FlashRoutine(color, duration));
    }

    private IEnumerator FlashRoutine(Color color, float duration)
    {
        float t = 0f;
        while (t < duration)
        {
            t += Time.unscaledDeltaTime;
            Color c = color;
            c.a = color.a * (1f - t / duration);
            _flash.color = c;
            yield return null;
        }
        _flash.color = new Color(1, 1, 1, 0);
        _flashCoroutine = null;
    }

    /// <summary>
    /// ボスHPバーを出す・更新する
    /// </summary>
    public void ShowBossBar(string bossName, int hp, int maxHp)
    {
        _bossBar.SetActive(true);
        _bossName.text = bossName;
        _bossRow.gameObject.SetActive(false);
        _bossFillImage.color = Danger;

        //「次のボスまで」から切り替わったときも満タンから
        if (!_bossBarIsHp)
        {
            _bossBarIsHp = true;
            Vector2 full = _bossFill.anchorMax;
            full.x = 1f;
            _bossFill.anchorMax = full;
        }

        _bossFillTarget = maxHp > 0 ? Mathf.Clamp01((float)hp / maxHp) : 0f;

        //出したばかりのときは満タンから
        if (hp == maxHp)
        {
            Vector2 max = _bossFill.anchorMax;
            max.x = 1f;
            _bossFill.anchorMax = max;
        }
    }

    public void HideBossBar()
    {
        _bossBar.SetActive(false);
        _bossBarIsHp = false;
    }

    /// <summary>
    /// ボスのHPバーと同じ場所に「次のボスまで◯m」を出す（近づくほどゲージがたまる）
    /// </summary>
    public void ShowApproach(float distance, float totalDistance, int bossNumber, int bossCount)
    {
        if (_bossBarIsHp) return;

        _bossBar.SetActive(true);
        _bossFillImage.color = ApproachColor;
        _bossName.text = "";
        _bossRow.gameObject.SetActive(true);
        _bossRow.Set("NEXT BOSS  ", Mathf.CeilToInt(distance), "m     BOSS ", bossNumber, " / ", bossCount);
        _bossFillTarget = totalDistance > 0f ? 1f - Mathf.Clamp01(distance / totalDistance) : 1f;
    }

    /// <summary>
    /// 電車が来る方向を知らせる（fromLeft: 左から来る）
    /// </summary>
    public void WarnTrain(bool fromLeft, float duration = 1.5f)
    {
        if (fromLeft) _warnLeftTime = duration;
        else _warnRightTime = duration;
    }

    // ===============================
    // UI を作る道具
    // ===============================

    private static float EaseOut(float t)
    {
        return 1f - (1f - t) * (1f - t);
    }

    private static TextMeshProUGUI CreateText(string name, RectTransform parent, float size, TextAlignmentOptions align)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);

        TextMeshProUGUI text = go.AddComponent<TextMeshProUGUI>();
        text.fontSize = size;
        text.fontStyle = FontStyles.Bold;
        text.alignment = align;
        text.raycastTarget = false;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.outlineWidth = 0.25f;
        text.outlineColor = new Color32(0, 0, 0, 255);
        return text;
    }

    //文字と数字画像を並べる行を作る
    private NumberRow CreateRow(string name, RectTransform parent, float numberHeight, float fontSize, float align)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        ((RectTransform)go.transform).sizeDelta = Vector2.zero;

        NumberRow row = go.AddComponent<NumberRow>();
        row.Font = _font;
        row.NumberHeight = numberHeight;
        row.FontSize = fontSize;
        row.Align = align;
        return row;
    }

    private static Image CreateImage(string name, RectTransform parent, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);

        Image image = go.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static void SetRect(RectTransform rect, Vector2 anchor, Vector2 size)
    {
        SetRect(rect, anchor, size, new Vector2(0.5f, 0.5f), Vector2.zero);
    }

    private static void SetRect(RectTransform rect, Vector2 anchor, Vector2 size, Vector2 pivot, Vector2 position)
    {
        rect.anchorMin = anchor;
        rect.anchorMax = anchor;
        rect.pivot = pivot;
        rect.sizeDelta = size;
        rect.anchoredPosition = position;
    }
}
