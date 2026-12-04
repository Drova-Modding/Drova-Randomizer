namespace DrovaRandomizer.Systems.Generation
{
    /// <summary>
    /// The rolled modifiers of one item variant. A weapon multiplies the damage it deals by
    /// <see cref="Power"/>, an armour piece its own stat bonuses. <c>Proc</c> is as in <see cref="EnemyAffix"/>.
    /// <c>Bonus</c> is "" or one of the bonus constants of <see cref="Affixes"/>, worth <c>BonusAmount</c>.
    /// <c>OnAttack</c> makes an armour piece's proc trigger on the wearer's hits instead of when the wearer is hit.
    /// A cursed item's <c>Curse</c> is its power and <c>Price</c> its downside, constants of <see cref="Affixes"/>, else "".
    /// </summary>
    internal readonly record struct ItemAffix(int Rarity, float Power, string Proc, string Bonus = "", int BonusAmount = 0, bool OnAttack = false,
        string Curse = "", string Price = "");
}
