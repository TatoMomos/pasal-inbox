namespace Pasal.Ai;

public sealed class AiOptions
{
    public const string Section = "Ai";

    /// <summary>Off by default, because every call costs money and sends customer text to the Claude API.</summary>
    public bool Enabled { get; set; }

    public string Model { get; set; } = "claude-opus-5-5";
}
