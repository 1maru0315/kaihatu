using System;
using System.Collections;
using UnityEngine;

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
//   x(1 + 0.25 x (体数-1)) と段階的に強くなる (1.0倍 / 1.25倍 / 1.5倍)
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
[SerializeField] private int relicCount = 0;
[SerializeField] private int playerMaxHp = 100;
private int playerHp = 100;
public int PlayerHp => playerHp;
public int PlayerMaxHp => playerMaxHp;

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
[SerializeField] private float stageHpStep = 0.25f; // 体ごとのHP増加率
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
public int RelicCount => relicCount;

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
Debug.Log($"[Battle] 敵の攻撃! プレイヤーHP {playerHp}/{playerMaxHp} (-{damage})");
OnPlayerHpChanged?.Invoke(playerHp, playerMaxHp);
OnEnemyAttack?.Invoke(damage);
}

// プレイヤー回復 (ステージ勝利 +20 / 敗北して戻ると全回復)
public void HealPlayer(int amount)
{
playerHp = Mathf.Min(playerMaxHp, playerHp + amount);
Debug.Log($"[Battle] プレイヤーHP回復 -> {playerHp}/{playerMaxHp}");
OnPlayerHpChanged?.Invoke(playerHp, playerMaxHp);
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

// 体ごとの敵HP: 1体目 x1.0, 2体目 x1.25, 3体目 x1.5 (stageHpStep で調整可)
private int ScaledEnemyHp(int number)
{
return Mathf.Max(1, Mathf.RoundToInt(stageBaseHp * (1f + stageHpStep * (number - 1))));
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
public int PredictDamage(CardData card, CardTrait trait = CardTrait.None)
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
return ApplyDamageModifiers(damage, trait);
}

// 特性とオーバードライブのダメージ倍率を適用する
private int ApplyDamageModifiers(int damage, CardTrait trait)
{
if (trait == CardTrait.Heavy) damage = Mathf.RoundToInt(damage * 2f);
else if (trait == CardTrait.Rapid) damage = Mathf.RoundToInt(damage * 0.6f);
if (overdriveActive) damage = Mathf.RoundToInt(damage * overdriveDamageMultiplier);
return damage;
}

// カード使用。HandController.SelectSlot から呼ばれる。
// 戻り値: 与えたダメージ。使用できなかった場合は -1。
public int UseCard(CardData card, int slotIndex, CardTrait trait = CardTrait.None)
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
// 白で繋いだ場合: 連鎖色は維持する。
// ただし連鎖色が白のときは、次に切った色を連鎖色として採用する。
if (ChainColor == CardColor.White && card.cardColor!= CardColor.White)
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

// 特性 (案H) とオーバードライブ (案A) の倍率を適用
damage = ApplyDamageModifiers(damage, trait);

// 時読み: 敵の次の攻撃を2秒遅らせる
if (trait == CardTrait.Time)
{
enemyAttackTimer = Mathf.Max(0f, enemyAttackTimer - 2.0f);
}

// 特大は敵の攻撃を中断する (案N)
if (isBurst) enemyAttackTimer = 0f;

// オーバードライブのゲージ蓄積 (案A)
if (!overdriveActive)
{
overdriveGauge = Mathf.Min(100f, overdriveGauge + (isBurst? 20f: 8f));
}

EnemyHp = Mathf.Max(0, EnemyHp - damage);
Debug.Log($"[Battle] スロット{slotIndex + 1}: {card.cardName} ({card.cardColor}{(card.isLinkCard? "/∞": "")}) " +
$"Pips:{ChainPips}/4 {LinkLevelLabel} -> {damage} DMG, 敵HP {EnemyHp}/{EnemyMaxHp}" +
(isBurst? (isLinkBurst? " ": " "): ""));
OnDamageDealt?.Invoke(damage, isBurst, isLinkBurst);
OnEnemyHpChanged?.Invoke(EnemyHp, EnemyMaxHp);
OnChainChanged?.Invoke();

// GCD: 特性で変動し、オーバードライブ中は半分になる
float gcd = gcdDuration;
if (trait == CardTrait.Heavy) gcd += 0.5f;
else if (trait == CardTrait.Rapid) gcd = 0.2f;
if (overdriveActive) gcd *= 0.5f;
gcdRemaining = gcd;

if (EnemyHp <= 0)
{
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

// ---- マップ / 報酬からの恒久強化 (仕様 2.4 / 3.7) ----
public void AddBaseDamage(int amount)
{
baseDamage += amount;
Debug.Log($"[Reward] 基礎威力 +{amount} -> {baseDamage}");
}

public void AddRelic(int count = 1)
{
relicCount += count;
}
}
