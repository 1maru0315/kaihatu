using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// ============================================================
// 手札・デッキ循環 (仕様書 3.2 / 3.5 / 3.6 準拠)
// - 初期デッキ15枚: 赤/緑/青 各 (通常4 + ∞リンク1)。テンプレートから自動構築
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
        public CardInstance(CardData d, CardTrait t) { data = d; trait = t; }
    }

    private readonly List<CardInstance> drawPile = new List<CardInstance>();
    private readonly List<CardInstance> discardPile = new List<CardInstance>();
    private readonly List<CardInstance> bonusCards = new List<CardInstance>(); // 報酬で恒久追加されたカード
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

    // 仕様 3.2: 赤/緑/青 各5枚 (通常4 + ∞1) = 15枚 + 報酬で追加された恒久カード
    // 特性の割り当て (案H): 通常4枚 = 特性なしx2 / 重撃x1 / 連撃x1、∞1枚 = 時読み
    public void BuildDeck()
    {
        drawPile.Clear();
        discardPile.Clear();
        hand = new CardInstance[4];

        AddTemplateSet(redCard, redLinkCard);
        AddTemplateSet(greenCard, greenLinkCard);
        AddTemplateSet(blueCard, blueLinkCard);
        drawPile.AddRange(bonusCards);

        Shuffle(drawPile);
        Debug.Log($"[Hand] デッキ構築: {drawPile.Count}枚");
    }

    private void AddTemplateSet(CardData normal, CardData link)
    {
        AddInstances(drawPile, normal, CardTrait.None, 2);
        AddInstances(drawPile, normal, CardTrait.Heavy, 1);
        AddInstances(drawPile, normal, CardTrait.Rapid, 1);
        AddInstances(drawPile, link, CardTrait.Time, 1);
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

        int damage = BattleManager.Instance.UseCard(inst.data, slotIndex, inst.trait);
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
            CardInstance inst = new CardInstance(whiteCard, CardTrait.None);
            bonusCards.Add(inst);
            discardPile.Add(inst);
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
                    int dmg = bm.PredictDamage(card, inst.trait);
                    slotViews[i].SetLabel(card.isLinkCard ? $"🔥 ∞ {dmg} DMG!" : $"⚡ {dmg} DMG!");
                }
                else
                {
                    // 特性名を常時表示し、繋がるカードには LINK を併記する
                    string label = TraitLabel(inst.trait);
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
