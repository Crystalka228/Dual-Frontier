namespace DualFrontier.DevBridge.Client.Replies;

/// <summary>What became of the input that was sent.</summary>
/// <param name="Events">The events the game got.</param>
/// <param name="Taken">Of these, the ones that something open on its screen took. The game drops the others.</param>
public sealed record InputSent(uint Events, uint Taken);
