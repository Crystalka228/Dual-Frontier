namespace DualFrontier.DevBridge.Client.Replies;

/// <summary>Whether a scene runs, and how many the engine has started, that one included.</summary>
public sealed record SceneState(bool Running, int Started);
