using System.Collections.Generic;
using UnityEngine;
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

    // 選んだ1枚を強化する
    public string UpgradeCardAt(int index)
    {
        if (!CanUpgradeAt(index)) return null;
        return UpgradeInstance(deckRecipe[index]);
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
                    string label = TraitLabel(inst.trait);
                    if (inst.upgraded && inst.trait != CardTrait.None) label += "＋";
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
