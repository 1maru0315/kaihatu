using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// ============================================================
// 手札・デッキ循環 (仕様書 3.2 / 3.5 / 3.6 準拠)
// - 初期デッキ12枚: 赤/緑/青 各 (通常3 + ∞リンク1)。テンプレートから自動構築
// - 手札は常時4枚、使用したカードは捨札へ行き、その場で1枚補充
// - NEXTスタンドに次の補充カードを常時表示
// - 山札が尽きたら捨札を自動シャッフルして山札に戻す
// - 操作: クリック (CardView経由) / キー 1=Q, 2=W, 3=E, 4=R の対応は
//   スロット1: [1]/[Q], スロット2: [2]/[W], スロット3: [3]/[E], スロット4: [4]/[R]
// ============================================================
public class HandController : MonoBehaviour
{
    [Header("手札スロットの CardView (左から1〜4)")]
    [SerializeField] private CardView[] slotViews = new CardView[4];

    [Header("NEXTカードの CardView (任意)")]
    [SerializeField] private CardView nextView;

    [Header("カード テンプレート (各色の実物アセットをセット)")]
    [SerializeField] private CardData redCard;
    [SerializeField] private CardData redLinkCard;
    [SerializeField] private CardData greenCard;
    [SerializeField] private CardData greenLinkCard;
    [SerializeField] private CardData blueCard;
    [SerializeField] private CardData blueLinkCard;
    [SerializeField] private CardData whiteCard; // 報酬「白カード追加」用

    // カード1枚の実体: アセット + コピーごとの特性 (案H)
    private class CardInstance
    {
        public CardData data;
        public CardTrait trait;
        public bool upgraded; // カード強化済みか (ローグライク強化B)
        public CardInstance(CardData d, CardTrait t) { data = d; trait = t; }
    }

    private readonly List<CardInstance> drawPile = new List<CardInstance>();
    private readonly List<CardInstance> discardPile = new List<CardInstance>();
    // ランを通して保持するデッキの中身 (追加/削除/強化はここへ反映される)
    private readonly List<CardInstance> deckRecipe = new List<CardInstance>();
    private bool recipeBuilt;
    private CardInstance currentOffer; // 報酬モーダル用に提示中の追加カード
    private CardInstance[] hand = new CardInstance[4];
    private bool labelFailed;

    // GCD中の見た目 (カードを暗くする) 用。CardView配下の Image を使う
    private const float GcdDimFactor = 0.55f;
    private readonly Image[] slotImages = new Image[4];
    private readonly Color[] slotBaseColors = new Color[4];
    private bool gcdDimmed;

    public int DrawPileCount => drawPile.Count;
    public int DiscardPileCount => discardPile.Count;
    public CardData NextCard => drawPile.Count > 0 ? drawPile[0].data : null;

    private void Start()
    {
        BuildDeck();
        DrawInitialHand();
        RefreshViews();

        // GCDの暗転用に、各スロットの背景 Image と素の色を覚えておく
        for (int i = 0; i < slotViews.Length; i++)
        {
            if (slotViews[i] == null) continue;
            slotImages[i] = slotViews[i].GetComponentInChildren<Image>(true);
            if (slotImages[i] != null) slotBaseColors[i] = slotImages[i].color;
        }
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Q)) SelectSlot(0);
        else if (Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.W)) SelectSlot(1);
        else if (Input.GetKeyDown(KeyCode.Alpha3) || Input.GetKeyDown(KeyCode.E)) SelectSlot(2);
        else if (Input.GetKeyDown(KeyCode.Alpha4) || Input.GetKeyDown(KeyCode.R)) SelectSlot(3);

        // オーバードライブ発動 (案A)
        if (Input.GetKeyDown(KeyCode.Space)) BattleManager.Instance?.TryActivateOverdrive();

        UpdateGcdDim();
    }

    // GCD中は手札カードを暗くして「今は切れない」ことを見た目で伝える
    private void UpdateGcdDim()
    {
        BattleManager bm = BattleManager.Instance;
        bool dim = bm != null && bm.IsBattleActive && !bm.IsGcdReady;
        if (dim == gcdDimmed) return;
        gcdDimmed = dim;

        for (int i = 0; i < slotImages.Length; i++)
        {
            if (slotImages[i] == null) continue;
            if (dim)
            {
                slotBaseColors[i] = slotImages[i].color;
                slotImages[i].color = slotBaseColors[i] * GcdDimFactor;
            }
            else
            {
                slotImages[i].color = slotBaseColors[i];
            }
        }
    }

    // 赤/緑/青 各4枚 (通常3 + ∞1) = 12枚 + ショップで追加された恒久カード
    // 特性の割り当て (案H): 通常3枚 = 特性なしx1 / 重撃x1 / 連撃x1、∞1枚 = 時読み
    // デッキの中身 (deckRecipe) はランを通して保持され、追加/削除/強化が反映される
    public void BuildDeck()
    {
        if (!recipeBuilt) BuildRecipe();

        drawPile.Clear();
        discardPile.Clear();
        hand = new CardInstance[4];
        drawPile.AddRange(deckRecipe);

        Shuffle(drawPile);
        Debug.Log($"[Hand] デッキ構築: {drawPile.Count}枚");
    }

    private void BuildRecipe()
    {
        deckRecipe.Clear();
        AddTemplateSet(redCard, redLinkCard);
        AddTemplateSet(greenCard, greenLinkCard);
        AddTemplateSet(blueCard, blueLinkCard);
        recipeBuilt = true;
    }

    private void AddTemplateSet(CardData normal, CardData link)
    {
        AddInstances(deckRecipe, normal, CardTrait.None, 1);
        AddInstances(deckRecipe, normal, CardTrait.Heavy, 1);
        AddInstances(deckRecipe, normal, CardTrait.Rapid, 1);
        AddInstances(deckRecipe, link, CardTrait.Time, 1);
    }

    // カードを恒久追加する (現在の戦闘の捨札にも混ぜる)
    private void AddCardPermanent(CardInstance inst)
    {
        if (!recipeBuilt) BuildRecipe();
        deckRecipe.Add(inst);
        discardPile.Add(inst);
    }

    // ---- ローグライク強化B: 報酬モーダルから使うデッキ編集 ----

    // 追加候補を1枚提示する (提示したカードは保持され、選ばれたら追加される)
    public string RollCardOffer()
    {
        CardData[] normals = { redCard, greenCard, blueCard };
        CardData[] links = { redLinkCard, greenLinkCard, blueLinkCard };
        int kind = Random.Range(0, 3); // 0=重撃, 1=連撃, 2=時読み(∞)
        int color = Random.Range(0, 3);
        CardData data = kind == 2 ? links[color] : normals[color];
        if (data == null)
        {
            // テンプレート未設定時のフォールバック
            foreach (CardData c in kind == 2 ? links : normals) if (c != null) { data = c; break; }
        }
        if (data == null) { currentOffer = null; return "追加できるカードがありません"; }
        CardTrait trait = kind == 0 ? CardTrait.Heavy : kind == 1 ? CardTrait.Rapid : CardTrait.Time;
        currentOffer = new CardInstance(data, trait);
        return DescribeCard(currentOffer);
    }

    // 提示中のカードの説明 (無ければ新しく提示する)
    public string CurrentOfferDescription()
    {
        if (currentOffer == null) return RollCardOffer();
        return DescribeCard(currentOffer);
    }

    // 提示中のカードをデッキに追加する。追加したカードの説明を返す
    public string AddOfferedCard()
    {
        if (currentOffer == null) return null;
        string desc = DescribeCard(currentOffer);
        AddCardPermanent(currentOffer);
        Debug.Log($"[Hand] カード追加: {desc} (デッキ {deckRecipe.Count}枚)");
        currentOffer = null;
        return desc;
    }

    public bool CanUpgrade()
    {
        if (!recipeBuilt) BuildRecipe();
        foreach (CardInstance inst in deckRecipe) if (!inst.upgraded) return true;
        return false;
    }

    // ランダムな1枚を強化する (鍛冶屋用): 特性なし -> 特性が目覚める / 特性あり -> 強化版
    public string UpgradeRandomCard()
    {
        if (!recipeBuilt) BuildRecipe();
        var candidates = new List<CardInstance>();
        foreach (CardInstance inst in deckRecipe) if (!inst.upgraded) candidates.Add(inst);
        if (candidates.Count == 0) return null;
        return UpgradeInstance(candidates[Random.Range(0, candidates.Count)]);
    }

    // ---- カード選択UI用 (ショップの強化/削除で対象を選ぶ) ----
    public int DeckCount
    {
        get { if (!recipeBuilt) BuildRecipe(); return deckRecipe.Count; }
    }

    public List<string> GetDeckDescriptions()
    {
        if (!recipeBuilt) BuildRecipe();
        var list = new List<string>();
        foreach (CardInstance inst in deckRecipe)
            list.Add(DescribeCard(inst) + (inst.upgraded && inst.trait != CardTrait.None ? "＋" : ""));
        return list;
    }

    public bool CanUpgradeAt(int index)
    {
        if (!recipeBuilt) BuildRecipe();
        return index >= 0 && index < deckRecipe.Count && !deckRecipe[index].upgraded;
    }

    // 選んだ1枚を、選んだ特性で強化する (ショップ用)。
    // 特性なし -> その特性に目覚める / 同じ特性 -> 強化版 / 別の特性 -> 付け替え。
    // いずれも強化版 (＋) の性能になる。
    public string UpgradeCardAt(int index, CardTrait chosenTrait)
    {
        if (!CanUpgradeAt(index) || chosenTrait == CardTrait.None) return null;
        CardInstance target = deckRecipe[index];
        string colorName = ColorName(target.data);
        string result;
        if (target.trait == CardTrait.None)
            result = $"{colorName}カードが「{TraitLabel(chosenTrait)}＋」に目覚めた！";
        else if (target.trait == chosenTrait)
            result = $"「{TraitLabel(chosenTrait)}」の{colorName}カードが強化された！";
        else
            result = $"{colorName}カードの特性が「{TraitLabel(target.trait)}」から「{TraitLabel(chosenTrait)}＋」に変わった！";
        target.trait = chosenTrait;
        target.upgraded = true;
        Debug.Log($"[Hand] カード強化: {result}");
        return result;
    }

    // デッキ各カードの効果説明 (カード名一覧と同順。効果が無ければ空文字)
    public List<string> GetDeckEffectDescriptions()
    {
        if (!recipeBuilt) BuildRecipe();
        var list = new List<string>();
        foreach (CardInstance inst in deckRecipe) list.Add(EffectDescription(inst));
        return list;
    }

    // カードの効果説明 (ホバー表示用)
    private string EffectDescription(CardInstance inst)
    {
        if (inst == null || inst.data == null) return "";
        var lines = new List<string>();
        switch (inst.trait)
        {
            case CardTrait.Heavy:
                lines.Add(inst.upgraded ? "重撃＋：ダメージ×2.5、GCD+0.5秒" : "重撃：ダメージ×2、GCD+0.5秒");
                break;
            case CardTrait.Rapid:
                lines.Add(inst.upgraded ? "連撃＋：ダメージ×0.8、GCD 0.1秒" : "連撃：ダメージ×0.6、GCD 0.2秒");
                break;
            case CardTrait.Time:
                lines.Add(inst.upgraded ? "時読み＋：敵の次の攻撃を3秒遅らせる" : "時読み：敵の次の攻撃を2秒遅らせる");
                break;
        }
        if (inst.data.cardColor == CardColor.White)
            lines.Add("白：どの色とも連鎖する万能カード");
        if (inst.data.isLinkCard)
            lines.Add("∞リンク：4連鎖目のバースト威力が高い");
        return string.Join("\n", lines);
    }

    // 選んだ1枚を削除する (デッキが8枚以下なら削除できない)
    public string RemoveCardAt(int index)
    {
        if (!recipeBuilt) BuildRecipe();
        if (index < 0 || index >= deckRecipe.Count || deckRecipe.Count <= 8) return null;
        CardInstance target = deckRecipe[index];
        string desc = $"{DescribeCard(target)}をデッキから削除（残り{deckRecipe.Count - 1}枚）";
        deckRecipe.RemoveAt(index);
        discardPile.Remove(target);
        Debug.Log($"[Hand] カード削除: {desc}");
        return desc;
    }

    private string UpgradeInstance(CardInstance target)
    {
        string colorName = ColorName(target.data);
        if (target.trait == CardTrait.None)
        {
            target.trait = Random.Range(0, 2) == 0 ? CardTrait.Heavy : CardTrait.Rapid;
            target.upgraded = true;
            Debug.Log($"[Hand] カード強化: {colorName}カードが {TraitLabel(target.trait)} に目覚めた");
            return $"{colorName}カードが「{TraitLabel(target.trait)}」に目覚めた！";
        }
        target.upgraded = true;
        Debug.Log($"[Hand] カード強化: {TraitLabel(target.trait)} の{colorName}カードを強化");
        return $"「{TraitLabel(target.trait)}」の{colorName}カードが強化された！";
    }

    public bool HasPlainCard()
    {
        if (!recipeBuilt) BuildRecipe();
        foreach (CardInstance inst in deckRecipe)
            if (inst.trait == CardTrait.None && !inst.data.isLinkCard && inst.data.cardColor != CardColor.White) return true;
        return false;
    }

    // 特性なしの通常カードをランダムに1枚、デッキから恒久削除する
    public string RemoveRandomPlainCard()
    {
        if (!recipeBuilt) BuildRecipe();
        var candidates = new List<CardInstance>();
        foreach (CardInstance inst in deckRecipe)
            if (inst.trait == CardTrait.None && !inst.data.isLinkCard && inst.data.cardColor != CardColor.White) candidates.Add(inst);
        if (candidates.Count == 0) return null;

        CardInstance target = candidates[Random.Range(0, candidates.Count)];
        deckRecipe.Remove(target);
        discardPile.Remove(target);
        string desc = $"{ColorName(target.data)}カードをデッキから削除（残り{deckRecipe.Count}枚）";
        Debug.Log($"[Hand] カード削除: {desc}");
        return desc;
    }

    private string DescribeCard(CardInstance inst)
    {
        if (inst == null || inst.data == null) return "";
        string traitPart = inst.trait == CardTrait.None ? "" : TraitLabel(inst.trait) + "の";
        string linkPart = inst.data.isLinkCard ? "∞" : "";
        return $"{traitPart}{ColorName(inst.data)}{linkPart}カード";
    }

    private string ColorName(CardData data)
    {
        if (data == null) return "";
        switch (data.cardColor)
        {
            case CardColor.Red: return "赤";
            case CardColor.Green: return "緑";
            case CardColor.Blue: return "青";
            default: return "白";
        }
    }

    private void AddInstances(List<CardInstance> list, CardData card, CardTrait trait, int count)
    {
        if (card == null)
        {
            Debug.LogWarning("[Hand] テンプレートに未設定のカードがあります。HandControllerのInspectorを確認してください。");
            return;
        }
        for (int i = 0; i < count; i++) list.Add(new CardInstance(card, trait));
    }

    private void DrawInitialHand()
    {
        for (int i = 0; i < hand.Length; i++) hand[i] = DrawOne();
    }

    // 山札の先頭 (インデックス0) を1枚引く。尽きたら捨札をリシャッフル (仕様 3.2)
    private CardInstance DrawOne()
    {
        if (drawPile.Count == 0)
        {
            if (discardPile.Count == 0) return null;
            drawPile.AddRange(discardPile);
            discardPile.Clear();
            Shuffle(drawPile);
            Debug.Log($"[Hand] 山札リシャッフル: {drawPile.Count}枚");
        }

        CardInstance card = drawPile[0];
        drawPile.RemoveAt(0);
        return card;
    }

    private void Shuffle(List<CardInstance> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    // CardView.OnClick とキーボード入力の共通入口 (CardViewが要求するメソッド)
    public void SelectSlot(int slotIndex)
    {
        if (slotIndex < 0 || slotIndex >= hand.Length) return;

        if (BattleManager.Instance == null)
        {
            Debug.LogWarning("[Hand] BattleManager がシーンにありません。");
            return;
        }

        CardInstance inst = hand[slotIndex];
        if (inst == null || inst.data == null)
        {
            Debug.Log($"[Hand] スロット{slotIndex + 1} は空です");
            return;
        }

        int damage = BattleManager.Instance.UseCard(inst.data, slotIndex, inst.trait, inst.upgraded);
        if (damage < 0)
        {
            // カウントダウン中・決着後・GCD中は使用できない
            return;
        }

        // 使用したカードは捨札へ、その場で1枚補充 (仕様 3.2)
        discardPile.Add(inst);
        hand[slotIndex] = DrawOne();
        RefreshViews();
    }

    // 勝利報酬「白カード追加」 (仕様 3.7): 恒久的に2枚追加し、現在の捨札にも入れる
    public void AddWhiteCards(int count = 2)
    {
        if (whiteCard == null)
        {
            Debug.LogWarning("[Hand] 白カードのテンプレートが未設定です。");
            return;
        }
        for (int i = 0; i < count; i++)
        {
            AddCardPermanent(new CardInstance(whiteCard, CardTrait.None));
        }
        Debug.Log($"[Reward] 白カード +{count}枚 (デッキ恒久追加)");
        RefreshViews();
    }

    public void RefreshViews()
    {
        for (int i = 0; i < slotViews.Length; i++)
        {
            if (slotViews[i] == null) continue;
            CardInstance inst = i < hand.Length ? hand[i] : null;
            slotViews[i].Setup(inst?.data, i);
            // 戦闘中のホバー表示は邪魔になるため出さない (効果はデッキ確認で見る)
        }

        if (nextView != null)
        {
            // NEXTはクリックしても使えないよう slotIndex = -1 で表示 (仕様 3.2)
            nextView.Setup(NextCard, -1);
        }

        // 暗転中にカードが差し替わったら、新しい色を素の色として覚え直して暗転を維持する
        if (gcdDimmed)
        {
            for (int i = 0; i < slotImages.Length; i++)
            {
                if (slotImages[i] == null) continue;
                slotBaseColors[i] = slotImages[i].color;
                slotImages[i].color = slotBaseColors[i] * GcdDimFactor;
            }
        }

        UpdateSlotLabels();
    }

    // リーチ予告ラベル (仕様 3.6): 3連鎖時に繋がるカードへ予告を出す
    private void UpdateSlotLabels()
    {
        if (labelFailed) return;
        BattleManager bm = BattleManager.Instance;
        if (bm == null) return;

        try
        {
            for (int i = 0; i < slotViews.Length; i++)
            {
                if (slotViews[i] == null) continue;
                CardInstance inst = i < hand.Length ? hand[i] : null;
                if (inst == null || inst.data == null) continue;
                CardData card = inst.data;

                if (bm.ChainPips == 3 && bm.WouldChain(card))
                {
                    int dmg = bm.PredictDamage(card, inst.trait, inst.upgraded);
                    slotViews[i].SetLabel(card.isLinkCard ? $"🔥 ∞ {dmg} DMG!" : $"⚡ {dmg} DMG!");
                }
                else
                {
                    // 特性名を常時表示し、繋がるカードには LINK を併記する (強化済みは ＋)
                    // ∞リンクカードは強化しても ∞ 表示を残す
                    string label = TraitLabel(inst.trait);
                    if (inst.upgraded && inst.trait != CardTrait.None) label += "＋";
                    if (card.isLinkCard) label = string.IsNullOrEmpty(label) ? "∞" : "∞ " + label;
                    if (bm.WouldChain(card) && bm.ChainPips > 0)
                        label = string.IsNullOrEmpty(label) ? "LINK" : label + " LINK";
                    slotViews[i].SetLabel(label);
                }
            }
        }
        catch (System.NullReferenceException)
        {
            // CardView.labelText が未割り当ての場合はラベル機能だけ無効化する
            labelFailed = true;
            Debug.LogWarning("[Hand] CardView の labelText が未設定のため、ラベル表示を無効化しました。");
        }
    }

    private string TraitLabel(CardTrait trait)
    {
        switch (trait)
        {
            case CardTrait.Heavy: return "重撃";
            case CardTrait.Rapid: return "連撃";
            case CardTrait.Time: return "時読み";
            default: return "";
        }
    }
}

// ============================================================
// カードの効果ホバー表示: カーソルを合わせると効果説明を出す。
// ショップの選択ボタンで使う (戦闘中の手札では出さない)。
// ============================================================
public class CardHoverTooltip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    public string tooltipText;
    public bool followMouse; // ツールチップ本体側だけ true

    private static GameObject panel;
    private static TextMeshProUGUI panelText;

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (!string.IsNullOrEmpty(tooltipText)) Show(tooltipText);
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        Hide();
    }

    private void Update()
    {
        if (!followMouse || panel == null || !panel.activeSelf) return;
        RectTransform rect = panel.GetComponent<RectTransform>();
        Vector3 pos = Input.mousePosition + new Vector3(0f, 80f, 0f);
        pos.x = Mathf.Clamp(pos.x, 230f, Screen.width - 230f);
        pos.y = Mathf.Clamp(pos.y, 60f, Screen.height - 60f);
        rect.position = pos;
    }

    private static void Show(string text)
    {
        EnsurePanel();
        if (panel == null) return;
        panelText.text = text;
        panel.SetActive(true);
        panel.transform.SetAsLastSibling();
    }

    private static void Hide()
    {
        if (panel != null) panel.SetActive(false);
    }

    private static void EnsurePanel()
    {
        if (panel != null) return;
        // 一番手前のCanvasに置く (デッキ確認パネルより前に出すため)
        Canvas canvas = null;
        foreach (Canvas candidate in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
        {
            if (!candidate.isRootCanvas) continue;
            if (canvas == null || candidate.sortingOrder >= canvas.sortingOrder) canvas = candidate;
        }
        if (canvas == null) return;

        panel = new GameObject("CardTooltip", typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(canvas.transform, false);
        RectTransform rect = panel.GetComponent<RectTransform>();
        rect.sizeDelta = new Vector2(460f, 100f);
        Image image = panel.GetComponent<Image>();
        image.color = new Color(0f, 0f, 0f, 0.85f);
        image.raycastTarget = false;

        GameObject textObject = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
        textObject.transform.SetParent(panel.transform, false);
        RectTransform textRect = textObject.GetComponent<RectTransform>();
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(12f, 8f);
        textRect.offsetMax = new Vector2(-12f, -8f);
        panelText = textObject.GetComponent<TextMeshProUGUI>();
        TextMeshProUGUI sample = FindAnyObjectByType<TextMeshProUGUI>();
        if (sample != null) panelText.font = sample.font;
        panelText.fontSize = 26;
        panelText.alignment = TextAlignmentOptions.Center;
        panelText.color = Color.white;
        panelText.raycastTarget = false;

        panel.AddComponent<CardHoverTooltip>().followMouse = true;
        panel.SetActive(false);
    }
}
