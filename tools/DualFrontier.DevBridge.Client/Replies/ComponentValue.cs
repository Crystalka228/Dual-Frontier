using System.Text.Json;
namespace DualFrontier.DevBridge.Client.Replies;

/// <summary>
/// One component of one entity, field by field; <c>Fields</c> is the object the engine sent, field name
/// to value.
/// </summary>
public sealed record ComponentValue(EntityRef Entity, string Component, string Owner, JsonElement Fields);
