using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================
// 戦闘UI接続 (仕様書 3.6 準拠)
// BattleManager のイベントとプロパティを画面表示につなぐ。
// すべての参照は任意。Inspectorで割り当てたものだけが動くので、
// まずは敵HP・タイマー・カウントダウンだけ繋げばよい。
// ============================================================
public class BattleUI : MonoBehaviour
{
    [Header("敵HP")]
    [SerializeField] private TextMeshProUGUI enemyNameText;
    [SerializeField] private TextMeshProUGUI enemyHpText;
    [SerializeField] private Slider enemyHpSlider;
    [SerializeField] private Image enemyHpBarFill; // Filled Image でも可

    [Header("タイマー")]
    [SerializeField] private TextMeshProUGUI timerText;
    [SerializeField] private Slider timerSlider;
    [SerializeField] private Image timerBarFill;

    [Header("連鎖 (仕様 3.6 連鎖色バッジ)")]
    [SerializeField] private TextMeshProUGUI chainColorText;
    [SerializeField] private TextMeshProUGUI chainPipsText;
    [SerializeField] private TextMeshProUGUI linkLevelText;
    [SerializeField] private TextMeshProUGUI baseDamageText;

    [Header("中央表示")]
    [SerializeField] private TextMeshProUGUI countdownText; // 3,2,1,FIGHT!!
    [SerializeField] private TextMeshProUGUI damagePopupText; // ダメージポップアップ
    [SerializeField] private TextMeshProUGUI resultText; // VICTORY / GAME OVER

    [Header("GCD (任意: 割り当てたものだけ動く)")]
    [SerializeField] private Slider gcdSlider;
    [SerializeField] private Image gcdBarFill;
    [SerializeField] private TextMeshProUGUI gcdText; // GCD中は "WAIT 0.x" を表示

    [Header("ステージ連戦 (任意)")]
    [SerializeField] private TextMeshProUGUI stageText; // "1 / 3 体目" (単体戦では空)

    [Header("プレイヤーHP (任意)")]
    [SerializeField] private TextMeshProUGUI playerHpText;
    [SerializeField] private Slider playerHpSlider;
    [SerializeField] private Image playerHpBarFill;

    [Header("オーバードライブ (任意)")]
    [SerializeField] private Slider odSlider;
    [SerializeField] private Image odBarFill;
    [SerializeField] private TextMeshProUGUI odText; // "OD 45%" / "OD READY" / 発動中は残り秒数
    [SerializeField] private Button odButton; // 押すと発動 (Spaceキーでも可)

    private BattleManager bm;
    private Coroutine popupRoutine;
    private Coroutine centerRoutine;

    private void Start()
    {
        bm = BattleManager.Instance;
        if (bm == null) bm = FindAnyObjectByType<BattleManager>();
        if (bm == null)
        {
            Debug.LogWarning("[BattleUI] BattleManager が見つかりません。");
            return;
        }

        bm.OnCountdownTick += HandleCountdownTick;
        bm.OnFightStarted += HandleFightStarted;
        bm.OnEnemyHpChanged += HandleHpChanged;
        bm.OnChainChanged += RefreshChain;
        bm.OnDamageDealt += HandleDamageDealt;
        bm.OnVictory += HandleVictory;
        bm.OnDefeat += HandleDefeat;
        bm.OnEnemySpawned += HandleEnemySpawned;
        bm.OnPlayerHpChanged += RefreshPlayerHp;
        bm.OnEnemyAttack += HandleEnemyAttack;
        bm.OnOverdriveStarted += HandleOverdriveStarted;
        bm.OnEnrageUp += HandleEnrageUp;
        bm.OnLevelUp += HandleLevelUp;
        if (odButton != null) odButton.onClick.AddListener(() => bm.TryActivateOverdrive());

        if (resultText != null) resultText.gameObject.SetActive(false);
        if (damagePopupText != null) damagePopupText.gameObject.SetActive(false);

        RefreshAll();
    }

    private void OnDestroy()
    {
        if (bm == null) return;
        bm.OnCountdownTick -= HandleCountdownTick;
        bm.OnFightStarted -= HandleFightStarted;
        bm.OnEnemyHpChanged -= HandleHpChanged;
        bm.OnChainChanged -= RefreshChain;
        bm.OnDamageDealt -= HandleDamageDealt;
        bm.OnVictory -= HandleVictory;
        bm.OnDefeat -= HandleDefeat;
        bm.OnEnemySpawned -= HandleEnemySpawned;
        bm.OnPlayerHpChanged -= RefreshPlayerHp;
        bm.OnEnemyAttack -= HandleEnemyAttack;
        bm.OnOverdriveStarted -= HandleOverdriveStarted;
        bm.OnEnrageUp -= HandleEnrageUp;
        bm.OnLevelUp -= HandleLevelUp;
    }

    private void HandleLevelUp(int level, int baseDamage)
    {
        ShowCenter($"LEVEL UP! Lv{level} 基礎威力 {baseDamage}", new Color(0.45f, 1f, 0.55f), 40);
        if (baseDamageText != null) baseDamageText.text = $"Lv{level} / 基礎威力 {baseDamage}";
    }

    private void HandleEnrageUp(int level)
    {
        ShowCenter($"敵が激昂! Lv{level}", new Color(1f, 0.55f, 0.2f), 42);
    }

    private void RefreshPlayerHp(int current, int max)
    {
        if (playerHpText != null) playerHpText.text = $"{current} / {max}";
        float ratio = max > 0 ? (float)current / max : 0f;
        if (playerHpSlider != null)
        {
            playerHpSlider.maxValue = 1f;
            playerHpSlider.value = ratio;
        }
        if (playerHpBarFill != null) playerHpBarFill.fillAmount = ratio;
    }

    private void HandleEnemyAttack(int damage)
    {
        ShowCenter($"敵の攻撃 -{damage}", new Color(1f, 0.35f, 0.35f), 38);
    }

    private void HandleOverdriveStarted()
    {
        ShowCenter("OVERDRIVE!!", new Color(1f, 0.85f, 0.2f), 52);
    }

    private void HandleEnemySpawned(int current, int total)
    {
        if (stageText != null) stageText.text = total > 1 ? $"{current} / {total} 体目" : "";
        if (current > 1) ShowCenter("NEXT ENEMY", Color.white, 40);
    }

    private void HandleVictory() => ShowResult("VICTORY!", new Color(1f, 0.85f, 0.2f));
    private void HandleDefeat() => ShowResult("GAME OVER", new Color(1f, 0.3f, 0.3f));

    private void Update()
    {
        if (bm == null) return;

        // 制限時間の代わりに「次の敵の攻撃まで」を表示する (激昂制, 2026-12-02)
        float nextAttack = bm.NextAttackIn;
        if (timerText != null)
        {
            if (nextAttack >= 0f && bm.IsBattleActive)
            {
                string enrage = bm.EnrageLevel > 0 ? $" 激昂Lv{bm.EnrageLevel}" : "";
                timerText.text = $"次の攻撃 {nextAttack:F1}{enrage}";
                timerText.color = nextAttack <= 1.0f
                    ? new Color(1f, 0.3f, 0.3f)
                    : Color.white;
            }
            else
            {
                timerText.text = "";
            }
        }
        float timerRatio = nextAttack >= 0f && bm.CurrentAttackInterval > 0f
            ? 1f - nextAttack / bm.CurrentAttackInterval : 0f;
        if (timerSlider != null) timerSlider.value = timerRatio;
        if (timerBarFill != null) timerBarFill.fillAmount = timerRatio;

        // GCDゲージ (満タン = 次のカードが切れる)
        if (gcdSlider != null) gcdSlider.value = bm.GcdRatio;
        if (gcdBarFill != null) gcdBarFill.fillAmount = bm.GcdRatio;
        if (gcdText != null) gcdText.text = bm.GcdRemaining > 0.01f ? $"WAIT {bm.GcdRemaining:F1}" : "";

        // プレイヤーHP (ポーリングでも追随する)
        RefreshPlayerHp(bm.PlayerHp, bm.PlayerMaxHp);

        // オーバードライブゲージ
        if (odSlider != null) odSlider.value = bm.OverdriveRatio;
        if (odBarFill != null) odBarFill.fillAmount = bm.OverdriveRatio;
        if (odText != null)
        {
            if (bm.IsOverdriveActive) odText.text = $"OD {bm.OverdriveRemaining:F0}s";
            else if (bm.IsOverdriveReady) odText.text = "OD READY!";
            else odText.text = $"OD {(int)bm.OverdriveGauge}%";
        }
    }

    private void RefreshAll()
    {
        HandleHpChanged(bm.EnemyHp, bm.EnemyMaxHp);
        RefreshChain();
        HandleEnemySpawned(bm.CurrentEnemyNumber, bm.StageEnemyCount);
    }

    private void HandleHpChanged(int current, int max)
    {
        if (enemyNameText != null) enemyNameText.text = bm != null ? bm.EnemyName : "";
        if (enemyHpText != null) enemyHpText.text = $"{current} / {max}";
        float ratio = max > 0 ? (float)current / max : 0f;
        if (enemyHpSlider != null)
        {
            enemyHpSlider.maxValue = 1f;
            enemyHpSlider.value = ratio;
        }
        if (enemyHpBarFill != null) enemyHpBarFill.fillAmount = ratio;
    }

    private void RefreshChain()
    {
        if (bm == null) return;

        if (chainColorText != null)
        {
            if (!bm.HasChainColor)
            {
                chainColorText.text = "自由";
                chainColorText.color = Color.white;
            }
            else
            {
                chainColorText.text = ColorLabel(bm.ChainColor);
                chainColorText.color = ColorTint(bm.ChainColor);
            }
        }

        if (chainPipsText != null)
        {
            string pips = "";
            for (int i = 0; i < 4; i++) pips += i < bm.ChainPips ? "●" : "○";
            chainPipsText.text = pips;
        }

        if (linkLevelText != null) linkLevelText.text = bm.LinkLevelLabel;
        if (baseDamageText != null) baseDamageText.text = $"Lv{bm.Level} / 基礎威力 {bm.BaseDamage}";
    }

    private void HandleCountdownTick(int number)
    {
        // 新しい戦闘の開始で、前回の結果表示 (VICTORY / GAME OVER) を消す
        HideResult();
        ShowCenter(number.ToString(), Color.white, 44);
    }

    private void HandleFightStarted()
    {
        HideResult();
        ShowCenter("FIGHT!!", new Color(1f, 0.85f, 0.2f, 1f), 56);
    }

    private void HideResult()
    {
        if (resultText != null) resultText.gameObject.SetActive(false);
    }

    private void ShowCenter(string text, Color color, int fontSize)
    {
        if (countdownText == null) return;
        if (centerRoutine != null) StopCoroutine(centerRoutine);
        centerRoutine = StartCoroutine(ShowCenterRoutine(text, color, fontSize));
    }

    private IEnumerator ShowCenterRoutine(string text, Color color, int fontSize)
    {
        countdownText.gameObject.SetActive(true);
        countdownText.text = text;
        countdownText.color = color;
        countdownText.fontSize = fontSize;
        yield return new WaitForSeconds(0.7f);
        countdownText.gameObject.SetActive(false);
    }

    // ダメージポップアップ (仕様 3.6): 通常=白, 特大=ゴールド拡大, ∞特大=赤で特大
    private void HandleDamageDealt(int damage, bool isBurst, bool isLinkBurst)
    {
        if (damagePopupText == null) return;
        if (popupRoutine != null) StopCoroutine(popupRoutine);
        popupRoutine = StartCoroutine(PopupRoutine(damage, isBurst, isLinkBurst));
    }

    private IEnumerator PopupRoutine(int damage, bool isBurst, bool isLinkBurst)
    {
        damagePopupText.gameObject.SetActive(true);
        damagePopupText.text = $"{damage}";
        if (isLinkBurst)
        {
            damagePopupText.color = new Color(1f, 0.25f, 0.2f);
            damagePopupText.fontSize = 64;
        }
        else if (isBurst)
        {
            damagePopupText.color = new Color(1f, 0.85f, 0.2f);
            damagePopupText.fontSize = 52;
        }
        else
        {
            damagePopupText.color = Color.white;
            damagePopupText.fontSize = 36;
        }

        yield return new WaitForSeconds(0.6f);
        damagePopupText.gameObject.SetActive(false);
    }

    private void ShowResult(string text, Color color)
    {
        if (resultText == null) return;
        resultText.gameObject.SetActive(true);
        resultText.text = text;
        resultText.color = color;
    }

    private string ColorLabel(CardColor color)
    {
        switch (color)
        {
            case CardColor.Red: return "赤(炎)";
            case CardColor.Green: return "緑(風)";
            case CardColor.Blue: return "青(氷)";
            case CardColor.White: return "白(万能)";
            default: return "自由";
        }
    }

    private Color ColorTint(CardColor color)
    {
        switch (color)
        {
            case CardColor.Red: return new Color(0.95f, 0.3f, 0.35f);
            case CardColor.Green: return new Color(0.2f, 0.8f, 0.45f);
            case CardColor.Blue: return new Color(0.15f, 0.55f, 1.0f);
            case CardColor.White: return new Color(0.95f, 0.95f, 0.95f);
            default: return Color.white;
        }
    }
}
