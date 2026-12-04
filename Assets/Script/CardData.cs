using UnityEngine;

// CardView.cs の switch (card.cardColor) で使われている4色
public enum CardColor
{
    Red,
    Green,
    Blue,
    White
}

// カード特性 (2026-12-02 バランス調整案H)
// デッキ構築時に HandController がコピーごとに割り当てる (アセット側は持たない)
public enum CardTrait
{
    None,   // 特性なし
    Heavy,  // 重撃: ダメージ x2、その代わり GCD +0.5秒
    Rapid,  // 連撃: ダメージ x0.6、その代わり GCD 0.2秒
    Time    // 時読み: 切ると敵の次の攻撃を 2秒 遅らせる
}

// カード1枚分のデータ (仕様書 3.2 / 3.4 準拠)
// ダメージはカード個別の数値では決まらず、基礎威力 x リンクレベル倍率、
// または4連鎖時の固定火力 (20 / ∞は40) で決まるため、power/cost は持たない。
// Unityエディタで 右クリック > Create > OVER-RUSH > Card Data から作成。
[CreateAssetMenu(fileName = "NewCard", menuName = "OVER-RUSH/Card Data")]
public class CardData : ScriptableObject
{
    [Header("表示 (CardViewが参照)")]
    public CardColor cardColor;
    public bool isLinkCard;

    [Header("基本情報")]
    public string cardName = "New Card";

    [TextArea]
    public string description;
}
