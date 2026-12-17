namespace ClaudeUsageMeter.Core.Secrets;

/// <summary>The result of checking a pasted key. <see cref="Key"/> is null when the box was empty.</summary>
public sealed record KeyCheck(bool Ok, string? Key, string? Problem)
{
    public static readonly KeyCheck Empty = new(true, null, null);
    public static KeyCheck Bad(string problem) => new(false, null, problem);
}

/// <summary>
/// Checks a key pasted into Settings before it goes to Credential Manager. Spend needs an
/// organization Admin key; a regular API key (which can spend money on models) or a sign-in token
/// is refused, so the app never holds anything it can't use.
/// </summary>
public static class AdminKeys
{
    public const string AnthropicId = "anthropic-api", OpenAIId = "openai-api";
    public const string AnthropicPrefix = "sk-ant-admin", OpenAIPrefix = "sk-admin-";

    /// <summary>The Credential Manager name that holds the key for an API source.</summary>
    public static string SecretNameFor(string sourceId) =>
        sourceId == AnthropicId ? SecretNames.AnthropicAdminKey : SecretNames.OpenAIAdminKey;

    public static KeyCheck Check(string sourceId, string? input)
    {
        var key = (input ?? "").Trim();
        if (key.Length == 0) return KeyCheck.Empty;
        if (key.Any(char.IsWhiteSpace)) return KeyCheck.Bad("Paste the key on its own, with no spaces or line breaks.");
        if (key.Any(c => c < 0x21 || c > 0x7E)) return KeyCheck.Bad("That doesn't look like a key.");
        if (key.Length < 20) return KeyCheck.Bad("That's too short to be a key.");
        if (key.Length > 400) return KeyCheck.Bad("That's too long to be a key.");

        var isAnthropic = key.StartsWith("sk-ant-", StringComparison.Ordinal);
        if (sourceId == AnthropicId)
        {
            if (key.StartsWith(AnthropicPrefix, StringComparison.Ordinal)) return new KeyCheck(true, key, null);
            if (key.StartsWith("sk-ant-api", StringComparison.Ordinal))
                return KeyCheck.Bad("That's a regular API key. Spend needs an Admin key, which starts with sk-ant-admin.");
            if (isAnthropic)
                return KeyCheck.Bad("That isn't an Admin key. Spend needs one that starts with sk-ant-admin.");
            if (key.StartsWith("sk-", StringComparison.Ordinal))
                return KeyCheck.Bad("That looks like an OpenAI key. Paste it under OpenAI API.");
            return KeyCheck.Bad("That doesn't look like an Anthropic Admin key (sk-ant-admin...).");
        }

        if (key.StartsWith(OpenAIPrefix, StringComparison.Ordinal)) return new KeyCheck(true, key, null);
        if (isAnthropic) return KeyCheck.Bad("That's an Anthropic key. Paste it under Anthropic API.");
        if (key.StartsWith("sk-", StringComparison.Ordinal))
            return KeyCheck.Bad("That's a regular API key. Spend needs an Admin key, which starts with sk-admin-.");
        return KeyCheck.Bad("That doesn't look like an OpenAI Admin key (sk-admin-...).");
    }
}
