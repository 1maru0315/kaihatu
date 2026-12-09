using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================
// OVER-RUSH BOARD RPG 行商人の店 (ショップモーダル)
// ※クラス名は RewardModal のまま (シーンの割り当てを壊さないため)。
//   中身は 2026-12-04 のショップ制に合わせて全面的に差し替えた。
// - 戦闘勝利では報酬を選ばない。勝利するとゴールドが自動で入る
//   (付与は MapManager 側)。この店はマップの「行商人の店」ノード
//   から開く (常時開けるわけではない)。
// - 商品は旧・報酬五択と同じ5つ。どれも何度でも買える:
//   1. HP回復 +30             … 35G (火力は撃破レベルアップで育つ)
//   2. 白カード +2枚          … 35G
//   3. カード追加 (提示1枚)   … 50G (買うたびに次の提示が抽選される)
//   4. カード強化 (カードと特性を選ぶ) … 45G (全て強化済みなら買えない)
//   5. カード削除 (選んで1枚) … 30G (デッキ8枚以下なら買えない)
// - 買った後も店は開いたまま。閉じるボタンでいつでも店を出られる。
//   店を閉じると OnClosed が発火し、MapManager がステータス表示を更新する。
// ============================================================
public class RewardModal : MonoBehaviour
{
    // 商品価格 (ゴールド)
    private const int HealPrice = 35;
    private const int HealAmount = 30;
    private const int WhitePrice = 35;
    private const int AddCardPrice = 50;
    private const int UpgradePrice = 45;
    private const int RemovePrice = 30;

    [Header("パネル (店を開くと表示する GameObject)")]
    [SerializeField] private GameObject rewardPanel;

    [Header("表示 (任意: 割り当てたものだけ動く)")]
    [SerializeField] private TextMeshProUGUI titleText;
    [SerializeField] private TextMeshProUGUI baseButtonText;
    [SerializeField] private TextMeshProUGUI whiteButtonText;
    [SerializeField] private TextMeshProUGUI addCardButtonText;
    [SerializeField] private TextMeshProUGUI upgradeButtonText;
    [SerializeField] private TextMeshProUGUI removeButtonText;
    [SerializeField] private TextMeshProUGUI resultText;

    [Header("ボタン")]
    [SerializeField] private Button baseDamageButton;
    [SerializeField] private Button whiteCardButton;
    [SerializeField] private Button addCardButton;
    [SerializeField] private Button upgradeButton;
    [SerializeField] private Button removeButton;
    [SerializeField] private Button closeButton; // 店を出る (いつでも押せる)

    // 店を閉じたときに発火 (MapManager がステータス表示を更新する)
    public event Action OnClosed;

    private BattleManager bm;
    private HandController handController;
    private bool shopOpen;

    // カード選択パネル (強化/削除の対象選び。コードで生成する)
    private GameObject selectPanel;
    private TextMeshProUGUI selectTitleText;
    private Transform selectGrid;
    private Button selectCancelButton;
    private bool selectingUpgrade;
    private bool inChoiceStep; // 強化内容を選ぶ段階か
    private int selectedCardIndex = -1;

    private void Start()
    {
        bm = BattleManager.Instance;
        if (bm == null) bm = FindAnyObjectByType<BattleManager>();
        handController = FindAnyObjectByType<HandController>();

        if (bm == null)
        {
            Debug.LogWarning("[Shop] BattleManager が見つかりません。");
            return;
        }

        if (baseDamageButton != null) baseDamageButton.onClick.AddListener(BuyHeal);
        if (whiteCardButton != null) whiteCardButton.onClick.AddListener(BuyWhiteCards);
        if (addCardButton != null) addCardButton.onClick.AddListener(BuyAddCard);
        if (upgradeButton != null) upgradeButton.onClick.AddListener(BuyUpgrade);
        if (removeButton != null) removeButton.onClick.AddListener(BuyRemove);
        if (closeButton != null) closeButton.onClick.AddListener(HidePanel);

        BuildSelectPanel();
        HidePanel();
    }

    private void OnDestroy()
    {
        if (baseDamageButton != null) baseDamageButton.onClick.RemoveListener(BuyHeal);
        if (whiteCardButton != null) whiteCardButton.onClick.RemoveListener(BuyWhiteCards);
        if (addCardButton != null) addCardButton.onClick.RemoveListener(BuyAddCard);
        if (upgradeButton != null) upgradeButton.onClick.RemoveListener(BuyUpgrade);
        if (removeButton != null) removeButton.onClick.RemoveListener(BuyRemove);
        if (closeButton != null) closeButton.onClick.RemoveListener(HidePanel);
    }

    // マップ画面の「行商人の店」ボタンから呼ばれる
    public void OpenShop()
    {
        if (bm == null) return;
        shopOpen = true;

        // 店を開くたびにカード追加の提示を抽選し直す
        if (handController != null) handController.RollCardOffer();

        if (resultText != null) resultText.text = "";
        RefreshShop();
        if (rewardPanel != null) rewardPanel.SetActive(true);
        Debug.Log($"[Shop] 行商人の店を開いた (所持金 {bm.Gold}G)");
    }

    private void RefreshShop()
    {
        if (bm == null) return;
        if (titleText != null) titleText.text = $"行商人の店 — 所持金 {bm.Gold}G";
        if (baseButtonText != null)
            baseButtonText.text = $"HP回復 +{HealAmount} ({HealPrice}G)\nHP {bm.PlayerHp}/{bm.PlayerMaxHp}";
        if (whiteButtonText != null)
            whiteButtonText.text = $"白カード +2枚 ({WhitePrice}G)\nどの色とも連鎖";
        if (handController != null)
        {
            if (addCardButtonText != null)
                addCardButtonText.text = $"カード追加 ({AddCardPrice}G)\n{handController.CurrentOfferDescription()}";
            if (upgradeButtonText != null)
                upgradeButtonText.text = $"カード強化 ({UpgradePrice}G)\n選んで1枚が目覚め/強化";
            if (removeButtonText != null)
                removeButtonText.text = $"カード削除 ({RemovePrice}G)\n選んで1枚を除去";
        }

        if (baseDamageButton != null) baseDamageButton.interactable = bm.Gold >= HealPrice && bm.PlayerHp < bm.PlayerMaxHp;
        if (whiteCardButton != null) whiteCardButton.interactable = handController != null && bm.Gold >= WhitePrice;
        if (addCardButton != null) addCardButton.interactable = handController != null && bm.Gold >= AddCardPrice;
        if (upgradeButton != null) upgradeButton.interactable = handController != null && bm.Gold >= UpgradePrice && handController.CanUpgrade();
        if (removeButton != null) removeButton.interactable = handController != null && bm.Gold >= RemovePrice && handController.DeckCount > 8;
    }

    private void AfterPurchase(string message)
    {
        if (resultText != null) resultText.text = message;
        RefreshShop();
    }

    // 商品1: HP回復 (火力は撃破レベルアップで育つため、店では売らない)
    // ※ボタン/テキストのフィールド名はシーン割り当て維持のため旧名のまま
    public void BuyHeal()
    {
        if (!shopOpen || bm == null || bm.Gold < HealPrice || bm.PlayerHp >= bm.PlayerMaxHp) return;
        bm.HealPlayer(HealAmount);
        bm.TrySpendGold(HealPrice);
        AfterPurchase($"HPが {bm.PlayerHp}/{bm.PlayerMaxHp} に回復！ (残り {bm.Gold}G)");
    }

    // 商品2: 白カード +2枚 (恒久。HandController が保持)
    public void BuyWhiteCards()
    {
        if (!shopOpen || bm == null || handController == null || bm.Gold < WhitePrice) return;
        handController.AddWhiteCards(2);
        bm.TrySpendGold(WhitePrice);
        AfterPurchase($"白カードを2枚追加！ (残り {bm.Gold}G)");
    }

    // 商品3: 提示された特性付きカードをデッキに +1枚。買うと次の提示が抽選される
    public void BuyAddCard()
    {
        if (!shopOpen || bm == null || handController == null || bm.Gold < AddCardPrice) return;
        string desc = handController.AddOfferedCard();
        if (desc == null) return;
        bm.TrySpendGold(AddCardPrice);
        handController.RollCardOffer(); // 次の提示
        AfterPurchase($"{desc} をデッキに追加！ (残り {bm.Gold}G)");
    }

    // 商品4: 選んだ1枚を強化 (特性の目覚め / 強化版)。支払いは選択後
    public void BuyUpgrade()
    {
        if (!shopOpen || bm == null || handController == null || bm.Gold < UpgradePrice) return;
        OpenCardSelect(true);
    }

    // 商品5: 選んだ1枚を削除 (デッキ圧縮)。支払いは選択後
    public void BuyRemove()
    {
        if (!shopOpen || bm == null || handController == null || bm.Gold < RemovePrice) return;
        OpenCardSelect(false);
    }

    // ---- カード選択パネル (強化/削除の対象選び) ----
    private void BuildSelectPanel()
    {
        if (rewardPanel == null || rewardPanel.transform.parent == null) return;
        TMP_FontAsset font = addCardButtonText != null ? addCardButtonText.font
            : (titleText != null ? titleText.font : null);

        selectPanel = new GameObject("CardSelectPanel", typeof(RectTransform), typeof(Image));
        selectPanel.transform.SetParent(rewardPanel.transform.parent, false);
        RectTransform panelRect = selectPanel.GetComponent<RectTransform>();
        panelRect.anchorMin = Vector2.zero;
        panelRect.anchorMax = Vector2.one;
        panelRect.offsetMin = Vector2.zero;
        panelRect.offsetMax = Vector2.zero;
        selectPanel.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.8f);

        selectTitleText = CreateText(selectPanel.transform, font, 36);
        RectTransform titleRect = selectTitleText.rectTransform;
        titleRect.anchorMin = new Vector2(0.5f, 1f);
        titleRect.anchorMax = new Vector2(0.5f, 1f);
        titleRect.anchoredPosition = new Vector2(0f, -60f);
        titleRect.sizeDelta = new Vector2(900f, 60f);

        GameObject gridObject = new GameObject("CardGrid", typeof(RectTransform), typeof(GridLayoutGroup));
        gridObject.transform.SetParent(selectPanel.transform, false);
        RectTransform gridRect = gridObject.GetComponent<RectTransform>();
        gridRect.anchorMin = new Vector2(0.5f, 0.5f);
        gridRect.anchorMax = new Vector2(0.5f, 0.5f);
        gridRect.anchoredPosition = new Vector2(0f, 20f);
        gridRect.sizeDelta = new Vector2(880f, 620f);
        GridLayoutGroup grid = gridObject.GetComponent<GridLayoutGroup>();
        grid.cellSize = new Vector2(280f, 64f);
        grid.spacing = new Vector2(12f, 12f);
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = 3;
        grid.childAlignment = TextAnchor.UpperCenter;
        selectGrid = gridObject.transform;

        Button cancel = CreateButton(selectPanel.transform, "キャンセル", font);
        selectCancelButton = cancel;
        RectTransform cancelRect = cancel.GetComponent<RectTransform>();
        cancelRect.anchorMin = new Vector2(0.5f, 0f);
        cancelRect.anchorMax = new Vector2(0.5f, 0f);
        cancelRect.anchoredPosition = new Vector2(0f, 60f);
        cancelRect.sizeDelta = new Vector2(240f, 56f);
        cancel.onClick.AddListener(OnSelectCancel);

        selectPanel.SetActive(false);
    }

    private TextMeshProUGUI CreateText(Transform parent, TMP_FontAsset font, int fontSize)
    {
        GameObject obj = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
        obj.transform.SetParent(parent, false);
        TextMeshProUGUI text = obj.GetComponent<TextMeshProUGUI>();
        if (font != null) text.font = font;
        text.fontSize = fontSize;
        text.alignment = TextAlignmentOptions.Center;
        text.color = Color.white;
        return text;
    }

    private Button CreateButton(Transform parent, string label, TMP_FontAsset font, int fontSize = 28)
    {
        GameObject obj = new GameObject("Button", typeof(RectTransform), typeof(Image), typeof(Button));
        obj.transform.SetParent(parent, false);
        obj.GetComponent<Image>().color = new Color(0.25f, 0.25f, 0.3f, 1f);
        TextMeshProUGUI text = CreateText(obj.transform, font, fontSize);
        RectTransform textRect = text.rectTransform;
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = Vector2.zero;
        textRect.offsetMax = Vector2.zero;
        text.text = label;
        return obj.GetComponent<Button>();
    }

    private void OpenCardSelect(bool upgradeMode)
    {
        if (selectPanel == null || handController == null) return;
        selectingUpgrade = upgradeMode;
        inChoiceStep = false;
        if (selectTitleText != null)
            selectTitleText.text = upgradeMode ? "強化するカードを選ぶ" : "削除するカードを選ぶ";

        for (int i = selectGrid.childCount - 1; i >= 0; i--)
            Destroy(selectGrid.GetChild(i).gameObject);

        TMP_FontAsset font = addCardButtonText != null ? addCardButtonText.font
            : (titleText != null ? titleText.font : null);
        var descriptions = handController.GetDeckDescriptions();
        var effects = handController.GetDeckEffectDescriptions();
        for (int i = 0; i < descriptions.Count; i++)
        {
            if (upgradeMode && !handController.CanUpgradeAt(i)) continue;
            int index = i;
            Button button = CreateButton(selectGrid, descriptions[i], font);
            button.gameObject.AddComponent<CardHoverTooltip>().tooltipText = effects[i];
            button.onClick.AddListener(() => OnCardSelected(index));
        }
        selectPanel.SetActive(true);
        selectPanel.transform.SetAsLastSibling();
    }

    private void OnCardSelected(int index)
    {
        if (handController == null || bm == null) return;
        if (selectingUpgrade)
        {
            selectedCardIndex = index;
            OpenUpgradeChoice();
            return;
        }
        string result = handController.RemoveCardAt(index);
        if (result == null) return;
        bm.TrySpendGold(RemovePrice);
        if (selectPanel != null) selectPanel.SetActive(false);
        AfterPurchase($"{result} (残り {bm.Gold}G)");
    }

    // 強化内容 (特性) を選ぶ段階。選んだ特性の強化版 (＋) になる
    private void OpenUpgradeChoice()
    {
        inChoiceStep = true;
        if (selectTitleText != null) selectTitleText.text = "強化内容を選ぶ";
        for (int i = selectGrid.childCount - 1; i >= 0; i--)
            Destroy(selectGrid.GetChild(i).gameObject);

        TMP_FontAsset font = addCardButtonText != null ? addCardButtonText.font
            : (titleText != null ? titleText.font : null);
        AddChoiceButton(font, "重撃＋\nダメージ×2.5 / GCD+0.5秒", CardTrait.Heavy);
        AddChoiceButton(font, "連撃＋\nダメージ×0.8 / GCD 0.1秒", CardTrait.Rapid);
        AddChoiceButton(font, "時読み＋\n敵の攻撃を3秒遅らせる", CardTrait.Time);
    }

    private void AddChoiceButton(TMP_FontAsset font, string label, CardTrait trait)
    {
        Button button = CreateButton(selectGrid, label, font, 24);
        button.onClick.AddListener(() => OnUpgradeChosen(trait));
    }

    private void OnUpgradeChosen(CardTrait trait)
    {
        if (handController == null || bm == null) return;
        string result = handController.UpgradeCardAt(selectedCardIndex, trait);
        if (result == null) return;
        bm.TrySpendGold(UpgradePrice);
        if (selectPanel != null) selectPanel.SetActive(false);
        AfterPurchase($"{result} (残り {bm.Gold}G)");
    }

    private void OnSelectCancel()
    {
        // 強化内容の選択中はカード一覧へ戻る。それ以外は閉じる (無課金)
        if (inChoiceStep) OpenCardSelect(true);
        else if (selectPanel != null) selectPanel.SetActive(false);
    }

    private void HidePanel()
    {
        bool wasOpen = shopOpen;
        shopOpen = false;
        if (rewardPanel != null) rewardPanel.SetActive(false);
        if (wasOpen) OnClosed?.Invoke();
    }
}
