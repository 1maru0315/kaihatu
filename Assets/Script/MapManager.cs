using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================
// OVER-RUSH BOARD RPG マップ (仕様書 2章準拠)
// - 9列(ステップ0〜8) x 3レーンのノードツリー。全15ノード。
//   列番号は仕様書本文の「ステップ0〜6」に合わせた。
//   ノード表の 1〜7 表記とのずれは、ここでは0始まりに統一した。
// - 1手番で必ず1列先へ進む。隣接レーン(上下1つまで)への移動可。
// - 戦闘ノード: BattleManager.StartBattle(敵名, HP, 制限時間)を呼ぶ。
//   Bonus Time は BattleManager が自動で加算する (仕様 2.4)。
// - 施設/宝箱/泉ノード: クリックした瞬間に効果を適用して進む。
//   ノード専門化 (2026-12-04): ショップで買えない効果に寄せた。
//   宝箱 = 装飾品 + 45G / 鍛冶屋 = カード強化1回無料 /
//   祠 = 次の戦闘だけ全ダメージ+25% / 命の泉 = HP+30 /
//   大霊泉 = HP+40 回復 + 最大HP+10。
// - 戦闘勝利では報酬を選ばない。ノードごとに決まったゴールドが
//   自動で入る (2026-12-04 ショップ制)。ショップは常時開けるのでは
//   なく、要所 (列3と、灼熱竜の後の列7) の「行商人の店」ノードに置く
//   (2026-12-07)。そのノードに進むと店が開き、現在地の間は再び
//   開ける。マップ復帰は戦闘画面の「マップに戻る」ボタン。
//   敗北時は同じノードに留まり、マップに戻って再挑戦できる。
// - 既存スクリプトの変更は不要。ただし BattleManager の
//   autoStartOnStart は OFFにすること。ONのままだとシーン開始時に
//   スライム戦が自動開始してマップと競合する。
// - デッキ/手札は1ランを通して保持される (v2の仕様)。戦闘ごとに
//   手札を引き直したい場合は HandController への1メソッド追加が
//   別途必要だが、このマップだけでは不要。
// ============================================================
public class MapManager : MonoBehaviour
{
    public enum NodeKind { Start, Battle, Chest, Spring, Facility, Shop }

    [System.Serializable]
    private class NodeDef
    {
        public int id;
        public string nodeName;
        public int column; // 0〜6 (ステップ0〜6)
        public int row;    // 0=上, 1=中, 2=下
        public NodeKind kind;
        public int enemyHp;
        public bool isBoss;
        public int baseBonus;   // 施設: 基礎威力の加算
        public int healAmount;  // 宝箱/泉: プレイヤーHPの回復量 (激昂制で時間→回復に変更)
        public int enemyCount;  // 戦闘: 連戦の体数
        public int attackDamage;   // 戦闘: 敵の攻撃ダメージ (案N)
        public float attackInterval; // 戦闘: 敵の攻撃間隔 (秒)
        public int goldReward;  // 戦闘: 勝利時に得るゴールド / 宝箱: 開けた時に得るゴールド
        public bool freeUpgrade;    // 鍛冶屋: カード強化1回無料
        public bool blessNextBattle; // 祠: 次の戦闘だけ全ダメージ+25%
        public int maxHpBonus;      // 大霊泉: 最大HPの恒久増加

        public NodeDef(int id, string nodeName, int column, int row, NodeKind kind,
            int enemyHp = 0, bool isBoss = false,
            int baseBonus = 0, int healAmount = 0, int enemyCount = 3,
            int attackDamage = 0, float attackInterval = 5f, int goldReward = 0,
            bool freeUpgrade = false, bool blessNextBattle = false, int maxHpBonus = 0)
        {
            this.id = id;
            this.nodeName = nodeName;
            this.column = column;
            this.row = row;
            this.kind = kind;
            this.enemyHp = enemyHp;
            this.isBoss = isBoss;
            this.baseBonus = baseBonus;
            this.healAmount = healAmount;
            this.enemyCount = enemyCount;
            this.attackDamage = attackDamage;
            this.attackInterval = attackInterval;
            this.goldReward = goldReward;
            this.freeUpgrade = freeUpgrade;
            this.blessNextBattle = blessNextBattle;
            this.maxHpBonus = maxHpBonus;
        }
    }

    // 仕様書 2.3 の全13ノード (ID順)。列は0始まりに統一。
    private static readonly NodeDef[] nodes = new NodeDef[]
    {
        new NodeDef(0,  "START",      0, 1, NodeKind.Start),
        new NodeDef(1,  "スライム",    1, 1, NodeKind.Battle, 200, attackDamage: 4, attackInterval: 5.0f, goldReward: 70),
        new NodeDef(2,  "赤衛兵",      2, 0, NodeKind.Battle, 400, attackDamage: 6, attackInterval: 4.5f, goldReward: 85),
        new NodeDef(3,  "要塞ゴーレム", 4, 0, NodeKind.Battle, 800, attackDamage: 10, attackInterval: 5.0f, goldReward: 105),
        new NodeDef(4,  "戦士の祠",    5, 0, NodeKind.Facility, blessNextBattle: true),
        new NodeDef(5,  "古の宝箱",    2, 1, NodeKind.Chest, goldReward: 45),
        new NodeDef(6,  "鍛冶屋",      4, 1, NodeKind.Facility, freeUpgrade: true),
        new NodeDef(7,  "怪力ゴブリン", 5, 1, NodeKind.Battle, 700, attackDamage: 7, attackInterval: 3.5f, goldReward: 95),
        new NodeDef(8,  "命の泉",      2, 2, NodeKind.Spring, healAmount: 30),
        new NodeDef(9,  "時の宝箱",    4, 2, NodeKind.Chest, goldReward: 45),
        new NodeDef(10, "大霊泉",      5, 2, NodeKind.Spring, healAmount: 40, maxHpBonus: 10),
        new NodeDef(11, "灼熱竜",      6, 1, NodeKind.Battle, 1600, attackDamage: 9, attackInterval: 4.0f, goldReward: 130),
        new NodeDef(12, "魔王",        8, 1, NodeKind.Battle, 10000, isBoss: true, attackDamage: 12, attackInterval: 4.0f, enemyCount: 1),
        new NodeDef(13, "行商人の店",  3, 1, NodeKind.Shop),
        new NodeDef(14, "行商人の店",  7, 1, NodeKind.Shop),
    };

    [Header("マップ / 戦闘の切り替え (両方とも割り当てる)")]
    [SerializeField] private GameObject mapRoot;    // ノードボタン類の親
    [SerializeField] private GameObject battleRoot; // 戦闘Canvas / 手札類の親

    [Header("ノードボタン (ID順 0〜14 に並べる)")]
    [SerializeField] private Button[] nodeButtons = new Button[15];

    [Header("表示 (任意: 割り当てたものだけ動く)")]
    [SerializeField] private TextMeshProUGUI[] nodeLabels; // ID順。未割り当て可
    [SerializeField] private TextMeshProUGUI statusBaseDamageText;
    [SerializeField] private TextMeshProUGUI statusBonusTimeText;
    [SerializeField] private TextMeshProUGUI statusRelicText;
    [SerializeField] private TextMeshProUGUI relicListText; // 所持装飾品と効果の一覧 (任意)
    [SerializeField] private TextMeshProUGUI currentNodeText;
    [SerializeField] private TextMeshProUGUI clearText; // 魔王撃破時に表示

    [Header("戦闘画面のボタン")]
    [SerializeField] private Button returnToMapButton; // 勝利/敗北後に押せる

    [Header("デッキ確認ボタン (マップ画面と戦闘画面に1つずつ)")]
    [SerializeField] private Button deckButtonMap;
    [SerializeField] private Button deckButtonBattle;


    private BattleManager bm;
    private RewardModal rewardModal;
    private HandController handController;

    // デッキ確認パネル (コードで生成する)
    private GameObject deckPanel;
    private TextMeshProUGUI deckTitleText;
    private Transform deckGrid;

    private int currentNodeId = 0;
    private readonly HashSet<int> visited = new HashSet<int>();
    private int pendingBattleNodeId = -1; // 戦闘中のノード。勝てばここへ進む
    private bool pendingBattleWon;

    public int CurrentNodeId => currentNodeId;
    public bool IsClear { get; private set; }

    private void Start()
    {
        bm = BattleManager.Instance;
        if (bm == null) bm = FindAnyObjectByType<BattleManager>();
        rewardModal = FindAnyObjectByType<RewardModal>();
        handController = FindAnyObjectByType<HandController>();

        if (bm == null)
        {
            Debug.LogWarning("[Map] BattleManager が見つかりません。");
            return;
        }

        bm.OnVictory += HandleVictory;
        bm.OnDefeat += HandleDefeat;

        for (int i = 0; i < nodeButtons.Length && i < nodes.Length; i++)
        {
            if (nodeButtons[i] == null) continue;
            int id = nodes[i].id;
            nodeButtons[i].onClick.AddListener(() => OnNodeClicked(id));
        }

        if (returnToMapButton != null)
        {
            returnToMapButton.interactable = false;
            returnToMapButton.onClick.AddListener(ReturnToMap);
        }

        if (rewardModal != null) rewardModal.OnClosed += RefreshStatus;

        BuildDeckViewer();
        if (deckButtonMap != null) deckButtonMap.onClick.AddListener(OpenDeckViewer);
        if (deckButtonBattle != null) deckButtonBattle.onClick.AddListener(OpenDeckViewer);

        if (clearText != null) clearText.gameObject.SetActive(false);

        // マップから開始する。戦闘側は非表示にしておく。
        if (mapRoot != null) mapRoot.SetActive(true);
        if (battleRoot != null) battleRoot.SetActive(false);

        if (bm.IsCountingDown || bm.IsBattleActive)
        {
            Debug.LogWarning("[Map] BattleManager の autoStartOnStart がONのままです。" +
                "シーン開始時にスライム戦が自動開始しています。InspectorでOFFにしてください。");
        }

        visited.Add(currentNodeId);
        RefreshMap();
        RefreshStatus();
    }

    private void OnDestroy()
    {
        if (bm != null)
        {
            bm.OnVictory -= HandleVictory;
            bm.OnDefeat -= HandleDefeat;
        }
        if (returnToMapButton != null) returnToMapButton.onClick.RemoveListener(ReturnToMap);
        if (rewardModal != null) rewardModal.OnClosed -= RefreshStatus;
    }

    // 行商人の店ノード用 (到着時と、現在地で再び押したときに開く)
    public void OpenShop()
    {
        if (rewardModal != null) rewardModal.OpenShop();
    }

    // 進めるノードか: 次の列・隣接レーン以内・未訪問 (仕様 2.2)
    private bool IsReachable(NodeDef node)
    {
        if (node == null || node.id == currentNodeId) return false;
        if (visited.Contains(node.id)) return false;
        NodeDef current = nodes[currentNodeId];
        if (node.column != current.column + 1) return false;
        return Mathf.Abs(node.row - current.row) <= 1;
    }

    private void RefreshMap()
    {
        for (int i = 0; i < nodes.Length; i++)
        {
            NodeDef node = nodes[i];
            if (i < nodeButtons.Length && nodeButtons[i] != null)
                nodeButtons[i].interactable = IsReachable(node)
                    || (node.kind == NodeKind.Shop && node.id == currentNodeId);

            if (nodeLabels != null && i < nodeLabels.Length && nodeLabels[i] != null)
            {
                string label = node.nodeName;
                if (node.kind == NodeKind.Battle)
                    label += $"\nHP {node.enemyHp}×{node.enemyCount}体 / {node.goldReward}G";
                else if (node.kind == NodeKind.Facility && node.freeUpgrade)
                    label += "\nカード強化 無料";
                else if (node.kind == NodeKind.Facility && node.blessNextBattle)
                    label += "\n次の戦闘 ダメージ+25%";
                else if (node.kind == NodeKind.Facility)
                    label += $"\n基礎+{node.baseBonus}";
                else if (node.kind == NodeKind.Chest)
                    label += $"\n装飾品 + {node.goldReward}G";
                else if (node.kind == NodeKind.Spring && node.maxHpBonus > 0)
                    label += $"\nHP+{node.healAmount} / 最大HP+{node.maxHpBonus}";
                else if (node.kind == NodeKind.Spring)
                    label += $"\nHP+{node.healAmount} 回復";
                else if (node.kind == NodeKind.Shop)
                    label += "\nショップ";
                if (visited.Contains(node.id)) label += " ✓";
                nodeLabels[i].text = label;
            }
        }
    }

    private void RefreshStatus()
    {
        if (bm == null) return;
        if (statusBaseDamageText != null)
            statusBaseDamageText.text = $"Lv{bm.Level} / 基礎威力 {bm.BaseDamage}";
        // 欄の名前は旧仕様のまま (シーンの割り当てを壊さないため)、中身はプレイヤーHP表示
        if (statusBonusTimeText != null)
            statusBonusTimeText.text = $"HP {bm.PlayerHp}/{bm.PlayerMaxHp}";
        if (statusRelicText != null)
            statusRelicText.text = $"装飾品 {bm.RelicCount}個 / {bm.Gold}G";
        if (relicListText != null)
        {
            var owned = bm.GetOwnedRelics();
            if (owned.Count == 0)
            {
                relicListText.text = "装飾品：なし";
            }
            else
            {
                var lines = new List<string>();
                foreach (RelicId relic in owned)
                    lines.Add($"{BattleManager.GetRelicName(relic)}：{BattleManager.GetRelicDescription(relic)}");
                relicListText.text = string.Join("\n", lines);
            }
        }
        if (currentNodeText != null)
            currentNodeText.text = $"現在: {nodes[currentNodeId].nodeName}";
    }

    private void OnNodeClicked(int id)
    {
        NodeDef node = nodes[id];

        // 現在地のショップは再び開ける
        if (node.kind == NodeKind.Shop && node.id == currentNodeId)
        {
            OpenShop();
            return;
        }

        if (!IsReachable(node)) return;

        if (node.kind == NodeKind.Battle)
        {
            EnterBattle(node);
            return;
        }

        // ショップノード: 進んで店を開く
        if (node.kind == NodeKind.Shop)
        {
            visited.Add(node.id);
            currentNodeId = node.id;
            RefreshMap();
            RefreshStatus();
            OpenShop();
            return;
        }

        // 施設/宝箱/泉はその場で効果を適用して進む (仕様 2.3 / ノード専門化)
        switch (node.kind)
        {
            case NodeKind.Facility:
                if (node.freeUpgrade)
                {
                    // 鍛冶屋: カード強化1回無料 (ショップでは45G)
                    string result = handController != null ? handController.UpgradeRandomCard() : null;
                    Debug.Log($"[Map] {node.nodeName}: カード強化無料 -> {result ?? "強化できるカードがありません"}");
                }
                else if (node.blessNextBattle)
                {
                    // 戦士の祠: 次の戦闘だけ全ダメージ+25%
                    bm.BlessNextBattle();
                    Debug.Log($"[Map] {node.nodeName}: 戦士の祝福を得た (次の戦闘 ダメージ+25%)");
                }
                else
                {
                    bm.AddBaseDamage(node.baseBonus);
                    Debug.Log($"[Map] {node.nodeName}: 基礎威力 +{node.baseBonus} -> {bm.BaseDamage}");
                }
                break;
            case NodeKind.Chest:
                // 宝箱: 装飾品 + ゴールド (回復は泉の専門にした)
                RelicId? relic = bm.GrantRandomRelic();
                bm.AddGold(node.goldReward);
                if (relic.HasValue)
                    Debug.Log($"[Map] {node.nodeName}: 装飾品「{BattleManager.GetRelicName(relic.Value)}」獲得 ({BattleManager.GetRelicDescription(relic.Value)}), +{node.goldReward}G");
                else
                    Debug.Log($"[Map] {node.nodeName}: 装飾品は全て所持済み, +{node.goldReward}G");
                break;
            case NodeKind.Spring:
                if (node.maxHpBonus > 0) bm.AddMaxHp(node.maxHpBonus);
                bm.HealPlayer(node.healAmount);
                Debug.Log($"[Map] {node.nodeName}: HP +{node.healAmount} 回復" +
                    (node.maxHpBonus > 0 ? $", 最大HP +{node.maxHpBonus} -> {bm.PlayerMaxHp}" : ""));
                break;
        }

        visited.Add(node.id);
        currentNodeId = node.id;
        RefreshMap();
        RefreshStatus();
    }

    private void EnterBattle(NodeDef node)
    {
        pendingBattleNodeId = node.id;
        pendingBattleWon = false;

        if (mapRoot != null) mapRoot.SetActive(false);
        if (battleRoot != null) battleRoot.SetActive(true);
        if (returnToMapButton != null) returnToMapButton.interactable = false;

        // 1フレーム待ってから開始する。BattleUI / RewardModal の
        // Start (イベント購読) が先に走るようにするため。
        StartCoroutine(StartBattleAfterFrame(node));
    }

    private IEnumerator StartBattleAfterFrame(NodeDef node)
    {
        yield return null;
        bm.StartStage(node.nodeName, node.enemyHp, node.enemyCount,
            node.attackDamage, node.attackInterval);
    }

    private void HandleVictory()
    {
        pendingBattleWon = true;

        // 勝利報酬はゴールド (ショップ制)。報酬の選択は行わない
        if (pendingBattleNodeId >= 0 && nodes[pendingBattleNodeId].goldReward > 0)
        {
            bm.AddGold(nodes[pendingBattleNodeId].goldReward);
            Debug.Log($"[Map] 勝利報酬: {nodes[pendingBattleNodeId].goldReward}G 獲得 (所持金 {bm.Gold}G)");
        }

        // ステージ勝利でプレイヤーHP回復 (案N。泉の加護の装飾品で +35 になる)
        bm.HealPlayer(bm.VictoryHealAmount);

        if (pendingBattleNodeId >= 0 && nodes[pendingBattleNodeId].isBoss)
        {
            IsClear = true;
            if (clearText != null)
            {
                clearText.gameObject.SetActive(true);
                clearText.text = "CLEAR! 魔王を倒した！";
            }
            Debug.Log("[Map] 魔王撃破! クリア!");
        }

        // 勝利時はそのまま「マップに戻る」を押せる (報酬モーダルは出ない)
        if (returnToMapButton != null) returnToMapButton.interactable = true;
    }

    private void HandleDefeat()
    {
        pendingBattleWon = false;
        // 敗北時はノードに進まない。マップに戻って同じノードに再挑戦できる。
        if (returnToMapButton != null) returnToMapButton.interactable = true;
    }

    // 戦闘画面の「マップに戻る」ボタン用
    public void ReturnToMap()
    {
        if (pendingBattleWon && pendingBattleNodeId >= 0)
        {
            visited.Add(pendingBattleNodeId);
            currentNodeId = pendingBattleNodeId;
        }

        // 敗北して戻る場合はプレイヤーHPを全回復する (詰み防止, 案N)
        if (!pendingBattleWon) bm.HealPlayer(bm.PlayerMaxHp);
        pendingBattleNodeId = -1;
        pendingBattleWon = false;

        if (battleRoot != null) battleRoot.SetActive(false);
        if (mapRoot != null) mapRoot.SetActive(true);
        if (returnToMapButton != null) returnToMapButton.interactable = false;

        RefreshMap();
        RefreshStatus();
    }

    // ---- デッキ確認 (いつでも開ける。開いている間は時間を止める) ----
    private void BuildDeckViewer()
    {
        if (mapRoot == null || mapRoot.transform.parent == null) return;
        TMP_FontAsset font = statusRelicText != null ? statusRelicText.font
            : (currentNodeText != null ? currentNodeText.font : null);

        deckPanel = new GameObject("DeckPanel", typeof(RectTransform), typeof(Image));
        deckPanel.transform.SetParent(mapRoot.transform.parent, false);
        RectTransform panelRect = deckPanel.GetComponent<RectTransform>();
        panelRect.anchorMin = Vector2.zero;
        panelRect.anchorMax = Vector2.one;
        panelRect.offsetMin = Vector2.zero;
        panelRect.offsetMax = Vector2.zero;
        deckPanel.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.85f);

        deckTitleText = CreateDeckText(deckPanel.transform, font, 36);
        RectTransform titleRect = deckTitleText.rectTransform;
        titleRect.anchorMin = new Vector2(0.5f, 1f);
        titleRect.anchorMax = new Vector2(0.5f, 1f);
        titleRect.anchoredPosition = new Vector2(0f, -60f);
        titleRect.sizeDelta = new Vector2(900f, 60f);

        GameObject gridObject = new GameObject("DeckGrid", typeof(RectTransform), typeof(GridLayoutGroup));
        gridObject.transform.SetParent(deckPanel.transform, false);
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
        deckGrid = gridObject.transform;

        GameObject closeObject = new GameObject("CloseButton", typeof(RectTransform), typeof(Image), typeof(Button));
        closeObject.transform.SetParent(deckPanel.transform, false);
        RectTransform closeRect = closeObject.GetComponent<RectTransform>();
        closeRect.anchorMin = new Vector2(0.5f, 0f);
        closeRect.anchorMax = new Vector2(0.5f, 0f);
        closeRect.anchoredPosition = new Vector2(0f, 60f);
        closeRect.sizeDelta = new Vector2(240f, 56f);
        closeObject.GetComponent<Image>().color = new Color(0.25f, 0.25f, 0.3f, 1f);
        TextMeshProUGUI closeText = CreateDeckText(closeObject.transform, font, 28);
        RectTransform closeTextRect = closeText.rectTransform;
        closeTextRect.anchorMin = Vector2.zero;
        closeTextRect.anchorMax = Vector2.one;
        closeTextRect.offsetMin = Vector2.zero;
        closeTextRect.offsetMax = Vector2.zero;
        closeText.text = "閉じる";
        closeObject.GetComponent<Button>().onClick.AddListener(CloseDeckViewer);

        deckPanel.SetActive(false);
    }

    private TextMeshProUGUI CreateDeckText(Transform parent, TMP_FontAsset font, int fontSize)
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

    private void OpenDeckViewer()
    {
        if (deckPanel == null || handController == null) return;
        var descriptions = handController.GetDeckDescriptions();
        var effects = handController.GetDeckEffectDescriptions();
        if (deckTitleText != null) deckTitleText.text = $"デッキ（{descriptions.Count}枚）";

        for (int i = deckGrid.childCount - 1; i >= 0; i--)
            Destroy(deckGrid.GetChild(i).gameObject);

        TMP_FontAsset font = statusRelicText != null ? statusRelicText.font
            : (currentNodeText != null ? currentNodeText.font : null);
        for (int i = 0; i < descriptions.Count; i++)
        {
            GameObject entry = new GameObject("DeckEntry", typeof(RectTransform), typeof(Image));
            entry.transform.SetParent(deckGrid, false);
            entry.GetComponent<Image>().color = new Color(0.2f, 0.2f, 0.25f, 1f);
            // 効果はホバーで表示する
            entry.AddComponent<CardHoverTooltip>().tooltipText = effects[i];
            TextMeshProUGUI text = CreateDeckText(entry.transform, font, 26);
            RectTransform textRect = text.rectTransform;
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = Vector2.zero;
            textRect.offsetMax = Vector2.zero;
            text.text = descriptions[i];
        }

        deckPanel.SetActive(true);
        deckPanel.transform.SetAsLastSibling();
        Time.timeScale = 0f; // 戦闘中でも安全に見られるよう止める
    }

    private void CloseDeckViewer()
    {
        if (deckPanel != null) deckPanel.SetActive(false);
        Time.timeScale = 1f;
    }
}
