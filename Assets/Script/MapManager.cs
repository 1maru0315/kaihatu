using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================
// OVER-RUSH BOARD RPG マップ (仕様書 2章準拠)
// - 7列(ステップ0〜6) x 3レーンのノードツリー。全13ノード。
//   列番号は仕様書本文の「ステップ0〜6」に合わせた。
//   ノード表の 1〜7 表記とのずれは、ここでは0始まりに統一した。
// - 1手番で必ず1列先へ進む。隣接レーン(上下1つまで)への移動可。
// - 戦闘ノード: BattleManager.StartBattle(敵名, HP, 制限時間)を呼ぶ。
//   Bonus Time は BattleManager が自動で加算する (仕様 2.4)。
// - 施設/宝箱/泉ノード: クリックした瞬間に効果を適用して進む。
//   鍛冶屋 基礎+8 / 祠 基礎+10 / 宝箱 Bonus+2.5s・装飾品+1 /
//   命の泉 +2.0s / 大霊泉 +3.0s。
// - 勝利報酬モーダルは BattleManager.OnVictory で自動表示される
//   ため、マップ復帰は「マップに戻る」ボタンで行う。報酬を選んで
//   パネルを閉じてから押すこと。先に押すと報酬が選べなくなるので注意。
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
    public enum NodeKind { Start, Battle, Chest, Spring, Facility }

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

        public NodeDef(int id, string nodeName, int column, int row, NodeKind kind,
            int enemyHp = 0, bool isBoss = false,
            int baseBonus = 0, int healAmount = 0, int enemyCount = 3,
            int attackDamage = 0, float attackInterval = 5f)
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
        }
    }

    // 仕様書 2.3 の全13ノード (ID順)。列は0始まりに統一。
    private static readonly NodeDef[] nodes = new NodeDef[]
    {
        new NodeDef(0,  "START",      0, 1, NodeKind.Start),
        new NodeDef(1,  "スライム",    1, 1, NodeKind.Battle, 200, attackDamage: 4, attackInterval: 5.0f),
        new NodeDef(2,  "赤衛兵",      2, 0, NodeKind.Battle, 400, attackDamage: 6, attackInterval: 4.5f),
        new NodeDef(3,  "要塞ゴーレム", 3, 0, NodeKind.Battle, 800, attackDamage: 10, attackInterval: 5.0f),
        new NodeDef(4,  "戦士の祠",    4, 0, NodeKind.Facility, baseBonus: 10),
        new NodeDef(5,  "古の宝箱",    2, 1, NodeKind.Chest, healAmount: 20),
        new NodeDef(6,  "鍛冶屋",      3, 1, NodeKind.Facility, baseBonus: 8),
        new NodeDef(7,  "怪力ゴブリン", 4, 1, NodeKind.Battle, 700, attackDamage: 7, attackInterval: 3.5f),
        new NodeDef(8,  "命の泉",      2, 2, NodeKind.Spring, healAmount: 30),
        new NodeDef(9,  "時の宝箱",    3, 2, NodeKind.Chest, healAmount: 20),
        new NodeDef(10, "大霊泉",      4, 2, NodeKind.Spring, healAmount: 50),
        new NodeDef(11, "灼熱竜",      5, 1, NodeKind.Battle, 1600, attackDamage: 9, attackInterval: 4.0f),
        new NodeDef(12, "魔王",        6, 1, NodeKind.Battle, 2500, isBoss: true, attackDamage: 12, attackInterval: 4.0f),
    };

    [Header("マップ / 戦闘の切り替え (両方とも割り当てる)")]
    [SerializeField] private GameObject mapRoot;    // ノードボタン類の親
    [SerializeField] private GameObject battleRoot; // 戦闘Canvas / 手札類の親

    [Header("ノードボタン (ID順 0〜12 に並べる)")]
    [SerializeField] private Button[] nodeButtons = new Button[13];

    [Header("表示 (任意: 割り当てたものだけ動く)")]
    [SerializeField] private TextMeshProUGUI[] nodeLabels; // ID順。未割り当て可
    [SerializeField] private TextMeshProUGUI statusBaseDamageText;
    [SerializeField] private TextMeshProUGUI statusBonusTimeText;
    [SerializeField] private TextMeshProUGUI statusRelicText;
    [SerializeField] private TextMeshProUGUI currentNodeText;
    [SerializeField] private TextMeshProUGUI clearText; // 魔王撃破時に表示

    [Header("戦闘画面のボタン")]
    [SerializeField] private Button returnToMapButton; // 勝利/敗北後に押せる

    private BattleManager bm;
    private RewardModal rewardModal;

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
                nodeButtons[i].interactable = IsReachable(node);

            if (nodeLabels != null && i < nodeLabels.Length && nodeLabels[i] != null)
            {
                string label = node.nodeName;
                if (node.kind == NodeKind.Battle)
                    label += $"\nHP {node.enemyHp}×{node.enemyCount}体";
                else if (node.kind == NodeKind.Facility)
                    label += $"\n基礎+{node.baseBonus}";
                else if (node.kind == NodeKind.Chest || node.kind == NodeKind.Spring)
                    label += $"\nHP+{node.healAmount} 回復";
                if (visited.Contains(node.id)) label += " ✓";
                nodeLabels[i].text = label;
            }
        }
    }

    private void RefreshStatus()
    {
        if (bm == null) return;
        if (statusBaseDamageText != null)
            statusBaseDamageText.text = $"基礎威力 {bm.BaseDamage}";
        // 欄の名前は旧仕様のまま (シーンの割り当てを壊さないため)、中身はプレイヤーHP表示
        if (statusBonusTimeText != null)
            statusBonusTimeText.text = $"HP {bm.PlayerHp}/{bm.PlayerMaxHp}";
        if (statusRelicText != null)
            statusRelicText.text = $"装飾品 {bm.RelicCount}個";
        if (currentNodeText != null)
            currentNodeText.text = $"現在: {nodes[currentNodeId].nodeName}";
    }

    private void OnNodeClicked(int id)
    {
        NodeDef node = nodes[id];
        if (!IsReachable(node)) return;

        if (node.kind == NodeKind.Battle)
        {
            EnterBattle(node);
            return;
        }

        // 施設/宝箱/泉はその場で効果を適用して進む (仕様 2.3)
        switch (node.kind)
        {
            case NodeKind.Facility:
                bm.AddBaseDamage(node.baseBonus);
                Debug.Log($"[Map] {node.nodeName}: 基礎威力 +{node.baseBonus} -> {bm.BaseDamage}");
                break;
            case NodeKind.Chest:
                bm.AddRelic(1);
                bm.HealPlayer(node.healAmount);
                Debug.Log($"[Map] {node.nodeName}: 装飾品 {bm.RelicCount}個, HP +{node.healAmount} 回復");
                break;
            case NodeKind.Spring:
                bm.HealPlayer(node.healAmount);
                Debug.Log($"[Map] {node.nodeName}: HP +{node.healAmount} 回復");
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

        // 魔王戦は報酬モーダルを出さない (仕様 3.1 / 3.7)
        if (rewardModal != null) rewardModal.SetBossBattle(node.isBoss);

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

        // ステージ勝利でプレイヤーHP +20 回復 (案N)
        bm.HealPlayer(20);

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

        // 非ボス戦ではこのあと報酬モーダルが出る。
        // 「マップに戻る」は報酬を選んで閉じてから押すこと。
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
}
