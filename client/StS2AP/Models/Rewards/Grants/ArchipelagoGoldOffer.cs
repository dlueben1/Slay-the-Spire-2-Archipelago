namespace StS2AP.Models;

/// <summary>
/// Raw AP gold and the amount to grant after applying Poverty.
/// </summary>
/// <param name="SourceAmount">The raw amount of gold represented by the offer before any reductions.</param>
/// <param name="GrantedAmount">
/// The amount of gold displayed and granted to the player. This may be lower than
/// <paramref name="SourceAmount"/> due to Poverty Ascension.
/// </param>
public readonly record struct ArchipelagoGoldOffer(int SourceAmount, int GrantedAmount);
