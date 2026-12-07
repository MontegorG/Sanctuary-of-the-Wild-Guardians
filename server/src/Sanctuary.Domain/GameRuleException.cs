namespace Sanctuary.Domain;

/// <summary>
/// A player tried something the game rules don't allow (not enough resources, pens full...).
/// The API turns these into 409 responses with the code, so the client can show a message.
/// </summary>
public class GameRuleException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
