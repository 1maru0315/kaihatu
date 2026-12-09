using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// 装飾品 (レリック, 2026-12-04 ローグライク強化A)
// 宝箱からランダムに1つ獲得し、ラン中ずっと効果が続く
public enum RelicId
{
    RedHeart,      // 赤の心臓: 赤カードのダメージ +20%
    SwiftGear,     // 疾風の歯車: GCD -0.1秒
    SpringBlessing,// 泉の加護: ステージ勝利の回復 20 -> 35
    BloodPact,     // 血の契約: ODゲージ +50%、最大HP -15
    WhiteSigil     // 白の紋章: 白カードを切ると OD +5
}

// ============================================================
// OVER-RUSH BOARD RPG 戦闘コア (仕様書 3章準拠)
// - カウントダウン 3,2,1,FIGHT の後に戦闘が始まる (3.1)
// - 連鎖 (同色 / 白=万能) で Pips 1/4〜4/4、4枚目で特大攻撃+レベル上昇 (3.3)
// - 通常: 基礎威力 x レベル倍率 (四捨五入) / 特大: (20 (∞は40) + (基礎威力-5)) x レベル倍率
// - レベル倍率: Lv1 x1.0 / Lv2 x1.6 / Lv3 x2.4 / LvMAX x3.5 (バランス調整 2026-11-30)
// - GCD: カードを切ると全スロット共通のクールダウン (初期値0.8秒) が発生し、
//   その間はカードを切れない (連打対策のバランス調整 2026-11-30)
// - ステージ連戦 (2026-11-30): 1ステージで複数体と連戦する。リンクレベルは
//   体が替わっても持ち越し、連鎖Pips/連鎖色はリセット。敵HPは体ごとに
//   0.5倍 / 1.0倍 / 1.5倍 (1体目は弱く、3体目は固い。2026-12-09)
// - プレイヤーHP (2026-12-02 案N): 敵は一定間隔で攻撃してくる。HP0でも敗北。
//   特大を当てると敵の攻撃タイマーがリセットされる (中断)。HPはランを通して
//   保持され、ステージ勝利で +20 回復、敗北してマップに戻ると全回復する。
// - オーバードライブ (2026-12-02 案A): カードを切るとゲージが溜まり (通常+8 /
//   特大+20)、満タンで Space またはボタンで発動。8秒間 ダメージx2 / GCD半分。
// - カード特性 (2026-12-02 案H): 重撃 (ダメx2 / GCD+0.5s)、連撃 (ダメx0.6 /
//   GCD 0.2s)、時読み (敵の次の攻撃を2秒遅らせる)。割り当ては HandController 側。
// - 制限時間の廃止と激昂 (2026-12-02): 負け条件はプレイヤーHP0のみ。敵は
//   30秒ごとに激昂Lvが上がり、攻撃間隔が短く・ダメージが大きくなる。
//   長引くほど詰むため、無限に粘ることはできない。
// - 基礎威力とプレイヤーHPはマップ側の強化を保持する (2.4)
// UIはイベント購読かプロパティのポーリングで接続する想定。
// ============================================================
public class BattleManager: MonoBehaviour
{
public static BattleManager Instance { get; private set;}

[Header("プレイヤー (マップ側で保持する値, 仕様 2.4)")]
[SerializeField] private int baseDamage = 5;
[SerializeField] private int playerMaxHp = 100;
private int playerHp = 100;
private readonly HashSet<RelicId> ownedRelics = new HashSet<RelicId>();
public int PlayerHp => playerHp;
public int PlayerMaxHp => Mathf.Max(10, playerMaxHp + (HasRelic(RelicId.BloodPact) ? -15 : 0));
public bool HasRelic(RelicId relic) => ownedRelics.Contains(relic);
public List<RelicId> GetOwnedRelics() => new List<RelicId>(ownedRelics);
public int VictoryHealAmount => HasRelic(RelicId.SpringBlessing) ? 35 : 20;

public static string GetRelicName(RelicId relic)
{
switch (relic)
{
case RelicId.RedHeart: return "赤の心臓";
case RelicId.SwiftGear: return "疾風の歯車";
case RelicId.SpringBlessing: return "泉の加護";
case RelicId.BloodPact: return "血の契約";
case RelicId.WhiteSigil: return "白の紋章";
default: return relic.ToString();
}
}

public static string GetRelicDescription(RelicId relic)
{
switch (relic)
{
case RelicId.RedHeart: return "赤カードのダメージ +20%";
case RelicId.SwiftGear: return "GCD -0.1秒";
case RelicId.SpringBlessing: return "ステージ勝利の回復が 20 -> 35";
case RelicId.BloodPact: return "ODゲージ +50%、最大HP -15";
case RelicId.WhiteSigil: return "白カードを切ると OD +5";
default: return "";
}
}

// 未所持の装飾品からランダムに1つ獲得する。全て所持済みなら null
public RelicId? GrantRandomRelic()
{
var candidates = new List<RelicId>();
foreach (RelicId relic in Enum.GetValues(typeof(RelicId)))
{
if (!ownedRelics.Contains(relic)) candidates.Add(relic);
}
if (candidates.Count == 0) return null;

RelicId granted = candidates[UnityEngine.Random.Range(0, candidates.Count)];
ownedRelics.Add(granted);
if (granted == RelicId.BloodPact)
{
playerHp = Mathf.Min(playerHp, PlayerMaxHp);
OnPlayerHpChanged?.Invoke(playerHp, PlayerMaxHp);
}
Debug.Log($"[Battle] 装飾品獲得: {GetRelicName(granted)} ({GetRelicDescription(granted)})");
return granted;
}

[Header("テスト用 敵設定 (マップ未接続時の自動開始用)")]
[SerializeField] private bool autoStartOnStart = true;
[SerializeField] private string testEnemyName = "スライム";
[SerializeField] private int testEnemyMaxHp = 200;
[SerializeField] private int testEnemyAttackDamage = 4;
[SerializeField] private float testEnemyAttackInterval = 5.0f;

[Header("カウントダウン (仕様 3.1)")]
[SerializeField] private float countdownSeconds = 3.0f;

[Header("GCD (バランス調整 2026-11-30)")]
[SerializeField] private float gcdDuration = 0.8f;
private float gcdRemaining = 0f;
public float GcdDuration => gcdDuration;
public float GcdRemaining => gcdRemaining;
public float GcdRatio => gcdDuration > 0f? 1f - Mathf.Clamp01(gcdRemaining / gcdDuration): 1f; // 1 = 使用可
public bool IsGcdReady => gcdRemaining <= 0f;

// ---- バトル状態 ----
public string EnemyName { get; private set;}
public int EnemyMaxHp { get; private set;}
public int EnemyHp { get; private set;}
public float StageElapsed { get; private set;}
public bool IsCountingDown { get; private set;}
public bool IsBattleActive { get; private set;}
public bool IsBattleOver { get; private set;}
public bool IsVictory { get; private set;}

// ---- ステージ連戦 (2026-11-30) ----
[SerializeField] private float stageHpStep = 0.25f; // 体ごとの攻撃力増加率 (HPは ScaledEnemyHp 参照)
private int stageBaseHp;
private int stageEnemyTotal = 1;
private int stageEnemyIndex = 1;
public int CurrentEnemyNumber => stageEnemyIndex;
public int StageEnemyCount => stageEnemyTotal;
public int EnemiesRemaining => stageEnemyTotal - stageEnemyIndex + 1;

// ---- 敵の攻撃と激昂 (2026-12-02 案N / 激昂制) ----
private int stageAttackDamage;
private float stageAttackInterval = 5f;
private float enemyAttackTimer;
public int EnrageLevel { get; private set; }
public float CurrentAttackInterval => stageAttackDamage <= 0? 0f:
Mathf.Max(1.2f, stageAttackInterval - 0.3f * EnrageLevel);
public float NextAttackIn => stageAttackDamage <= 0? -1f:
Mathf.Max(0f, CurrentAttackInterval - enemyAttackTimer);
public int CurrentAttackDamage => stageAttackDamage <= 0? 0:
Mathf.RoundToInt(stageAttackDamage * (1f + stageHpStep * (stageEnemyIndex - 1)) * (1f + 0.2f * EnrageLevel));

// ---- オーバードライブ (2026-12-02 案A) ----
[SerializeField] private float overdriveDuration = 8f;
[SerializeField] private float overdriveDamageMultiplier = 2f;
private float overdriveGauge; // 0〜100
private bool overdriveActive;
private float overdriveRemaining;
public float OverdriveGauge => overdriveGauge;
public bool IsOverdriveActive => overdriveActive;
public bool IsOverdriveReady => !overdriveActive && overdriveGauge >= 100f;
public float OverdriveRemaining => overdriveRemaining;
public float OverdriveRatio => overdriveActive? (overdriveDuration > 0f? overdriveRemaining / overdriveDuration: 0f): overdriveGauge / 100f;

// ---- プレイヤー状態 ----
public int BaseDamage => baseDamage;
public int RelicCount => ownedRelics.Count;

// ---- 通貨 (2026-12-04 ショップ制) ----
// 戦闘勝利で獲得し、マップの行商人で使う
private int gold;
public int Gold => gold;

public void AddGold(int amount)
{
if (amount <= 0) return;
gold += amount;
Debug.Log($"[Shop] ゴールド +{amount} -> {gold}G");
OnGoldChanged?.Invoke(gold);
}

public bool TrySpendGold(int price)
{
if (price < 0 || gold < price) return false;
gold -= price;
Debug.Log($"[Shop] ゴールド -{price} -> {gold}G");
OnGoldChanged?.Invoke(gold);
return true;
}

// ---- 連鎖状態 (仕様 3.3) ----
// LinkLevel: 1=Lv1, 2=Lv2, 3=Lv3, 4=LvMAX
public int LinkLevel { get; private set;} = 1;
public int ChainPips { get; private set;} = 0;
public bool HasChainColor { get; private set;}
public CardColor ChainColor { get; private set;}
private bool lastCardWasWhite;

public float LevelMultiplier
{
get
{
switch (LinkLevel)
{
case 2: return 1.6f;
case 3: return 2.4f;
case 4: return 3.5f;
default: return 1.0f;
}
}
}

public string LinkLevelLabel => LinkLevel >= 4? "Lv MAX": $"Lv {LinkLevel}";

// ---- UI接続用イベント ----
public event Action OnBattleStarted;
public event Action<int> OnCountdownTick; // 3,2,1
public event Action OnFightStarted;
public event Action<int, int> OnEnemyHpChanged; // 現在HP, 最大HP
public event Action<int, bool, bool> OnDamageDealt; // ダメージ, 特大か, ∞特大か
public event Action OnChainChanged;
public event Action OnVictory;
public event Action OnDefeat;
public event Action<int, int> OnEnemySpawned; // 何体目, 全体数 (連戦用)
public event Action<int, int> OnPlayerHpChanged; // 現在HP, 最大HP
public event Action<int> OnEnemyAttack; // 受けたダメージ
public event Action OnOverdriveStarted;
public event Action OnOverdriveEnded;
public event Action<int> OnEnrageUp; // 新しい激昂Lv
public event Action<int> OnGoldChanged; // 所持ゴールド
public event Action<int, int> OnLevelUp; // レベル, 基礎威力

private Coroutine battleRoutine;

private void Awake()
{
if (Instance!= null && Instance!= this)
{
Destroy(gameObject);
return;
}
Instance = this;
}

private void OnDestroy()
{
if (Instance == this) Instance = null;
}

private void Start()
{
if (autoStartOnStart)
{
StartBattle(testEnemyName, testEnemyMaxHp);
}
}

private void Update()
{
if (gcdRemaining > 0f) gcdRemaining = Mathf.Max(0f, gcdRemaining - Time.deltaTime);

if (overdriveActive)
{
overdriveRemaining -= Time.deltaTime;
if (overdriveRemaining <= 0f)
{
overdriveActive = false;
overdriveRemaining = 0f;
Debug.Log("[Battle] オーバードライブ終了");
OnOverdriveEnded?.Invoke();
}
}
}

// オーバードライブ発動 (Spaceキー / UIボタンから呼ぶ)
public bool TryActivateOverdrive()
{
if (!IsOverdriveReady || !IsBattleActive || IsBattleOver) return false;
overdriveActive = true;
overdriveRemaining = overdriveDuration;
overdriveGauge = 0f;
Debug.Log($"[Battle] オーバードライブ発動! {overdriveDuration:F0}秒間 ダメージx{overdriveDamageMultiplier} / GCD半分");
OnOverdriveStarted?.Invoke();
return true;
}

// プレイヤーへのダメージ (敵の攻撃)
public void DamagePlayer(int damage)
{
if (damage <= 0) return;
playerHp = Mathf.Max(0, playerHp - damage);
Debug.Log($"[Battle] 敵の攻撃! プレイヤーHP {playerHp}/{PlayerMaxHp} (-{damage})");
OnPlayerHpChanged?.Invoke(playerHp, PlayerMaxHp);
OnEnemyAttack?.Invoke(damage);
}

// プレイヤー回復 (ステージ勝利 +20 / 敗北して戻ると全回復)
public void HealPlayer(int amount)
{
playerHp = Mathf.Min(PlayerMaxHp, playerHp + amount);
Debug.Log($"[Battle] プレイヤーHP回復 -> {playerHp}/{PlayerMaxHp}");
OnPlayerHpChanged?.Invoke(playerHp, PlayerMaxHp);
}

// 単体戦闘 (テスト用)。マップ側は StartStage を使う
public void StartBattle(string enemyName, int enemyMaxHp)
{
StartStage(enemyName, enemyMaxHp, 1, testEnemyAttackDamage, testEnemyAttackInterval);
}

// マップ側からはノードのパラメータでこれを呼ぶ (連戦ステージ)
public void StartStage(string enemyName, int enemyBaseHp, int enemyCount,
int enemyAttackDamage = 0, float enemyAttackInterval = 5f)
{
if (battleRoutine!= null) StopCoroutine(battleRoutine);

stageBaseHp = Mathf.Max(1, enemyBaseHp);
stageEnemyTotal = Mathf.Max(1, enemyCount);
stageEnemyIndex = 1;
stageAttackDamage = Mathf.Max(0, enemyAttackDamage);
stageAttackInterval = Mathf.Max(0.5f, enemyAttackInterval);
enemyAttackTimer = 0f;
StageElapsed = 0f;
EnrageLevel = 0;
overdriveGauge = 0f;
overdriveActive = false;
overdriveRemaining = 0f;

// 祠の祝福はこの戦闘1回だけ有効 (開始時に消費する)
blessActive = blessNextBattle;
blessNextBattle = false;
if (blessActive) Debug.Log("[Battle] 戦士の祝福が発動: 全ダメージ +25%");

EnemyName = enemyName;
EnemyMaxHp = ScaledEnemyHp(stageEnemyIndex);
EnemyHp = EnemyMaxHp;

LinkLevel = 1;
ChainPips = 0;
HasChainColor = false;
lastCardWasWhite = false;

IsCountingDown = true;
IsBattleActive = false;
IsBattleOver = false;
IsVictory = false;
gcdRemaining = 0f;

Debug.Log($"[Battle] {EnemyName} HP:{EnemyMaxHp} 敵攻撃:{stageAttackDamage}ダメ/{stageAttackInterval:F1}秒 基礎威力:{baseDamage}");
OnBattleStarted?.Invoke();
OnEnemyHpChanged?.Invoke(EnemyHp, EnemyMaxHp);
OnChainChanged?.Invoke();
OnEnemySpawned?.Invoke(stageEnemyIndex, stageEnemyTotal);

battleRoutine = StartCoroutine(BattleFlow());
}

// 体ごとの敵HP: 1体目 x0.5 (弱い), 2体目 x1.0 (普通), 3体目 x1.5 (固い)
// 例: スライム (基準200) は 100 / 200 / 300。単体戦 (魔王) は基準HPそのまま
private int ScaledEnemyHp(int number)
{
if (stageEnemyTotal <= 1) return Mathf.Max(1, stageBaseHp);
float multiplier = 0.5f + 0.5f * (number - 1);
return Mathf.Max(1, Mathf.RoundToInt(stageBaseHp * multiplier));
}

// 敵を倒したとき: 残りがいれば次の敵を出す。リンクレベルは持ち越し、
// 連鎖Pips/連鎖色はリセットする。タイマーは止まらない。
private void AdvanceToNextEnemy()
{
stageEnemyIndex++;
EnemyMaxHp = ScaledEnemyHp(stageEnemyIndex);
EnemyHp = EnemyMaxHp;
ChainPips = 0;
HasChainColor = false;
lastCardWasWhite = false;
enemyAttackTimer = 0f;

Debug.Log($"[Battle] 次の敵: {stageEnemyIndex}体目 {EnemyName} HP:{EnemyMaxHp} (リンクレベル {LinkLevelLabel} 維持)");
OnEnemyHpChanged?.Invoke(EnemyHp, EnemyMaxHp);
OnChainChanged?.Invoke();
OnEnemySpawned?.Invoke(stageEnemyIndex, stageEnemyTotal);
}

private IEnumerator BattleFlow()
{
// カウントダウン中はタイマーを減らさない (仕様 3.1)
int ticks = Mathf.CeilToInt(countdownSeconds);
for (int i = ticks; i >= 1; i--)
{
Debug.Log($"[Battle] {i}");
OnCountdownTick?.Invoke(i);
yield return new WaitForSeconds(1.0f);
}

IsCountingDown = false;
IsBattleActive = true;
Debug.Log("[Battle] FIGHT!!");
OnFightStarted?.Invoke();

while (!IsBattleOver)
{
StageElapsed += Time.deltaTime;

// 激昂: 30秒ごとにLvが上がり、敵の攻撃が速く・強くなる
int newEnrage = Mathf.FloorToInt(StageElapsed / 30f);
if (newEnrage > EnrageLevel)
{
EnrageLevel = newEnrage;
Debug.Log($"[Battle] 敵が激昂! Lv{EnrageLevel} (攻撃間隔 {CurrentAttackInterval:F1}秒 / 攻撃 {CurrentAttackDamage})");
OnEnrageUp?.Invoke(EnrageLevel);
}

// 敵の攻撃 (案N): 一定間隔でプレイヤーHPを削る。特大で中断できる
if (stageAttackDamage > 0)
{
enemyAttackTimer += Time.deltaTime;
if (enemyAttackTimer >= CurrentAttackInterval)
{
enemyAttackTimer = 0f;
DamagePlayer(CurrentAttackDamage);
if (playerHp <= 0)
{
EndBattle(false);
yield break;
}
}
}
yield return null;
}
}

// このカードが現在の連鎖に繋がるか (仕様 3.3 / リーチ予告 3.6 用)
public bool WouldChain(CardData card)
{
if (card == null) return false;
if (!HasChainColor) return true;
if (card.cardColor == ChainColor) return true;
if (card.cardColor == CardColor.White) return true;
if (lastCardWasWhite) return true;
return false;
}

// このカードを今切った場合のダメージ (予告表示用。状態は変えない)
public int PredictDamage(CardData card, CardTrait trait = CardTrait.None, bool upgraded = false)
{
if (card == null) return 0;
bool isFourth = WouldChain(card) && ChainPips == 3;
int damage;
if (isFourth)
{
damage = Mathf.RoundToInt(((card.isLinkCard? 40: 20) + (baseDamage - 5)) * LevelMultiplier);
}
else
{
damage = Mathf.RoundToInt(baseDamage * LevelMultiplier);
}
return ApplyDamageModifiers(damage, trait, upgraded, card);
}

// 特性・強化・装飾品・オーバードライブのダメージ倍率を適用する
private int ApplyDamageModifiers(int damage, CardTrait trait, bool upgraded, CardData card)
{
if (trait == CardTrait.Heavy) damage = Mathf.RoundToInt(damage * (upgraded ? 2.5f : 2f));
else if (trait == CardTrait.Rapid) damage = Mathf.RoundToInt(damage * (upgraded ? 0.8f : 0.6f));
if (card != null && card.cardColor == CardColor.Red && HasRelic(RelicId.RedHeart))
damage = Mathf.RoundToInt(damage * 1.2f);
if (blessActive) damage = Mathf.RoundToInt(damage * 1.25f);
if (overdriveActive) damage = Mathf.RoundToInt(damage * overdriveDamageMultiplier);
return damage;
}

// カード使用。HandController.SelectSlot から呼ばれる。
// 戻り値: 与えたダメージ。使用できなかった場合は -1。
public int UseCard(CardData card, int slotIndex, CardTrait trait = CardTrait.None, bool upgraded = false)
{
if (card == null) return -1;
if (!IsBattleActive || IsBattleOver) return -1;
if (gcdRemaining > 0f) return -1; // GCD中は使用不可 (この場合カードは消費されない)

bool chains = WouldChain(card);
bool isBurst = false;
bool isLinkBurst = false;
int damage;

if (!chains)
{
// 異色: ゲージだけ新色の1枚目にリセット。レベルは維持 (仕様 3.3)
ChainColor = card.cardColor;
HasChainColor = true;
ChainPips = 1;
damage = Mathf.RoundToInt(baseDamage * LevelMultiplier);
}
else
{
if (!HasChainColor)
{
ChainColor = card.cardColor;
HasChainColor = true;
ChainPips = 1;
}
else
{
ChainPips++;
// 白は万能の橋: 直前のカードが白なら、次に切った色が新しい連鎖色になる。
// (例: 青→白→赤 で連鎖が続き、連鎖色は赤に切り替わる)
if (lastCardWasWhite && card.cardColor!= CardColor.White)
{
ChainColor = card.cardColor;
}
}

if (ChainPips >= 4)
{
// 4連鎖: 特大攻撃 + レベル上昇 (仕様 3.3 / 3.4)
isBurst = true;
isLinkBurst = card.isLinkCard;
damage = Mathf.RoundToInt(((card.isLinkCard? 40: 20) + (baseDamage - 5)) * LevelMultiplier);
if (LinkLevel < 4) LinkLevel++;
ChainPips = 0;
HasChainColor = false;
}
else
{
damage = Mathf.RoundToInt(baseDamage * LevelMultiplier);
}
}

lastCardWasWhite = card.cardColor == CardColor.White;

// 特性・強化・装飾品 (案H / ローグライク強化) とオーバードライブ (案A) の倍率を適用
damage = ApplyDamageModifiers(damage, trait, upgraded, card);

// 時読み: 敵の次の攻撃を遅らせる (強化版は3秒)
if (trait == CardTrait.Time)
{
enemyAttackTimer = Mathf.Max(0f, enemyAttackTimer - (upgraded ? 3f : 2f));
}

// 特大は敵の攻撃を中断する (案N)
if (isBurst) enemyAttackTimer = 0f;

// オーバードライブのゲージ蓄積 (案A + 装飾品)
if (!overdriveActive)
{
float gain = isBurst ? 20f : 8f;
if (HasRelic(RelicId.BloodPact)) gain *= 1.5f;
if (card.cardColor == CardColor.White && HasRelic(RelicId.WhiteSigil)) gain += 5f;
overdriveGauge = Mathf.Min(100f, overdriveGauge + gain);
}

EnemyHp = Mathf.Max(0, EnemyHp - damage);
Debug.Log($"[Battle] スロット{slotIndex + 1}: {card.cardName} ({card.cardColor}{(card.isLinkCard? "/∞": "")}) " +
$"Pips:{ChainPips}/4 {LinkLevelLabel} -> {damage} DMG, 敵HP {EnemyHp}/{EnemyMaxHp}" +
(isBurst? (isLinkBurst? " ": " "): ""));
OnDamageDealt?.Invoke(damage, isBurst, isLinkBurst);
OnEnemyHpChanged?.Invoke(EnemyHp, EnemyMaxHp);
OnChainChanged?.Invoke();

// GCD: 特性で変動し、装飾品で短縮され、オーバードライブ中は半分になる
float gcd = gcdDuration;
if (trait == CardTrait.Heavy) gcd += 0.5f;
else if (trait == CardTrait.Rapid) gcd = upgraded ? 0.1f : 0.2f;
if (HasRelic(RelicId.SwiftGear)) gcd = Mathf.Max(0.05f, gcd - 0.1f);
if (overdriveActive) gcd *= 0.5f;
gcdRemaining = gcd;

if (EnemyHp <= 0)
{
OnEnemyDefeated();
if (stageEnemyIndex < stageEnemyTotal) AdvanceToNextEnemy();
else EndBattle(true);
}

return damage;
}

private void EndBattle(bool victory)
{
IsBattleOver = true;
IsVictory = victory;
IsBattleActive = false;
IsCountingDown = false;

if (battleRoutine!= null)
{
StopCoroutine(battleRoutine);
battleRoutine = null;
}

if (victory)
{
Debug.Log($"[Battle] 勝利! {EnemyName} を倒した (経過 {StageElapsed:F0}秒 / 激昂Lv{EnrageLevel})");
OnVictory?.Invoke();
}
else
{
Debug.Log($"[Battle] プレイヤーHP0… ゲームオーバー (敵HP {EnemyHp}/{EnemyMaxHp} / 経過 {StageElapsed:F0}秒)");
OnDefeat?.Invoke();
}
}

// ---- レベルアップ (2026-12-07) ----
// 敵を1体倒すごとにレベルが上がり、基礎威力 +2。火力成長は
// ショップ購入ではなく撃破で得る (ショップはデッキ構築と生存用)。
private int killCount;
public int Level => 1 + killCount;

private void OnEnemyDefeated()
{
killCount++;
baseDamage += 2;
Debug.Log($"[Battle] レベルアップ! Lv{Level} 基礎威力 {baseDamage}");
OnLevelUp?.Invoke(Level, baseDamage);
}

// ---- マップ / 報酬からの恒久強化 (仕様 2.4 / 3.7) ----
public void AddBaseDamage(int amount)
{
baseDamage += amount;
Debug.Log($"[Reward] 基礎威力 +{amount} -> {baseDamage}");
}

// 最大HPの恒久増加 (大霊泉。現在HPは増えないので、回復と組み合わせて使う)
public void AddMaxHp(int amount)
{
playerMaxHp += amount;
Debug.Log($"[Map] 最大HP +{amount} -> {PlayerMaxHp}");
OnPlayerHpChanged?.Invoke(playerHp, PlayerMaxHp);
}

// ---- 戦士の祠の祝福 (2026-12-04 ノード専門化) ----
// 次の戦闘1回だけ、全ダメージ +25%。StartStage で消費される
private bool blessNextBattle;
private bool blessActive;
public bool IsBlessActive => blessActive;

public void BlessNextBattle()
{
blessNextBattle = true;
Debug.Log("[Map] 戦士の祝福: 次の戦闘は全ダメージ +25%");
}

public void AddRelic(int count = 1)
{
// 互換用: 装飾品は GrantRandomRelic で実体を獲得する方式に移行した
for (int i = 0; i < count; i++) GrantRandomRelic();
}
}
