using System.Text.Json.Serialization;
using Vocabula.Core;
using Vocabula.Resources;

namespace Vocabula.Ai;

/// <summary>Settings › Assistant, kept in settings.json under <c>Assistant</c> (TDD 12).</summary>
public sealed class AssistantSettings
{
    public ModelProvider Provider { get; set; } = ModelProvider.Anthropic;

    public string Model { get; set; } = ChatProviders.DefaultModel(ModelProvider.Anthropic);

    /// <summary>
    /// The base address of an OpenAI-compatible service.  Kept while Anthropic or OpenAI is chosen, which use their own
    /// addresses.
    /// </summary>
    public string Endpoint { get; set; } = string.Empty;

    /// <summary>API keys by provider name, encrypted with DPAPI (SecretStore).</summary>
    public Dictionary<string, string> ApiKeys { get; set; } = [];

    /// <summary>The most tokens in one reply (256 to 64000).  16000 as in Mycelia: reasoning models count their reasoning in it.</summary>
    public const int DefaultMaxTokens = 16000;

    public int MaxTokens { get; set; } = DefaultMaxTokens;

    /// <summary>The most model turns (each may call tools) for one request.</summary>
    public int MaxSteps { get; set; } = 20;

    /// <summary>Extra instructions added to every conversation.</summary>
    public string Instructions { get; set; } = string.Empty;

    /// <summary>Never ask before a tool runs (every Ask counts as Allow), except tools that always ask.  Off by default.</summary>
    public bool SkipApprovals { get; set; }

    /// <summary>Start Ollama's server when a request needs it (an Ollama address only).  Off by default.</summary>
    public bool AutoStartOllama { get; set; }

    /// <summary>
    /// The context Ollama gives the model, in tokens, sent with each request.  Without it Ollama picks one from the video
    /// memory: 4,096 for qwen3:8b on an 8 GB card, less than the prompt and tools.  16,384 fitted qwen3:8b wholly on
    /// that card in Mycelia (LLM_Assistant_Approach 4).
    /// </summary>
    public const int DefaultOllamaContext = 16384;
    public const int MinOllamaContext = 2048;
    public const int MaxOllamaContext = 131072;

    public int OllamaContext { get; set; } = DefaultOllamaContext;

    /// <summary>Let an Ollama model that can think (qwen3) think before it answers.  Off by default: slower, and it fills the context.</summary>
    public bool OllamaThink { get; set; }

    /// <summary>Policies for the tools that differ from their defaults.</summary>
    public Dictionary<string, ToolPolicy> ToolPolicies { get; set; } = [];

    /// <summary>Other programs on this computer may use the Assistant's tools (the MCP server, TDD 12).</summary>
    public McpServerSettings Server { get; set; } = new();

    /// <summary>Other MCP servers whose tools the Assistant may use (#22, TDD 12.9): Settings › Assistant › MCP servers.</summary>
    public List<Mcp.McpServerConfig> McpServers { get; set; } = [];

    /// <summary>What the person pays per million tokens, by <see cref="PriceKey"/> (#16).  Only models with a price set are kept.</summary>
    public Dictionary<string, ModelPrice> Prices { get; set; } = [];

    /// <summary>The currency the prices are in, as the person writes it (GBP, EUR, $…); shown after amounts.</summary>
    public string Currency { get; set; } = string.Empty;

    /// <summary>The most a term extraction run may cost, in <see cref="Currency"/>; null for no limit (#16).</summary>
    public decimal? ExtractionLimit { get; set; }

    /// <summary>A model's key in <see cref="Prices"/>: the service and the model's name.</summary>
    public static string PriceKey(ModelProvider provider, string model) => $"{provider}/{model.Trim()}";

    public ModelPrice? PriceFor(ModelProvider provider, string model) =>
        Prices.TryGetValue(PriceKey(provider, model), out var price) && price.IsSet ? price : null;

    /// <summary>The price of the model chosen now, or null.</summary>
    [JsonIgnore]
    public ModelPrice? Price => PriceFor(Provider, Model);

    /// <summary>Whether requests stay on this computer, and so cost nothing.</summary>
    [JsonIgnore]
    public bool IsLocal => ChatProviders.IsLocal(Provider, Endpoint);

    public string GetApiKey(ModelProvider provider) =>
        ApiKeys.TryGetValue(provider.ToString(), out var stored) ? SecretStore.Unprotect(stored) : string.Empty;

    public void SetApiKey(ModelProvider provider, string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) ApiKeys.Remove(provider.ToString());
        else ApiKeys[provider.ToString()] = SecretStore.Protect(key.Trim());
    }

    /// <summary>What a request to the chosen service needs, with this longest answer.</summary>
    public ChatProviderOptions ProviderOptions(int maxTokens) => new(Provider, Model, GetApiKey(Provider), Endpoint, maxTokens,
        Math.Clamp(OllamaContext, MinOllamaContext, MaxOllamaContext), OllamaThink);

    [JsonIgnore]
    public bool HasKey => !ChatProviders.NeedsKey(Provider, Endpoint) || GetApiKey(Provider).Length > 0;

    [JsonIgnore]
    public string ProviderName => Provider switch
    {
        ModelProvider.Anthropic => "Anthropic",
        ModelProvider.OpenAI => "OpenAI",
        _ => ChatProviders.IsLocal(Provider, Endpoint) ? Strings.Asst_LocalAiService : Strings.Asst_AiService,
    };

    [JsonIgnore]
    public string ModelLine => $"{ProviderName} · {Model}";
}

/// <summary>Settings › Other programs: vocabula's MCP server (TDD 12).</summary>
public sealed class McpServerSettings
{
    /// <summary>Mycelia's port is 47821; vocabula's is its own, so both can run.</summary>
    public const int DefaultPort = 47831;

    /// <summary>Let other programs on this computer use the tools; off by default.</summary>
    public bool Enabled { get; set; }

    public int Port { get; set; } = DefaultPort;

    /// <summary>The bearer token every request must carry, DPAPI-encrypted (SecretStore); made when first switched on.</summary>
    public string Token { get; set; } = string.Empty;

    /// <summary>A new random token: 32 bytes, Base64url.</summary>
    public static string NewToken() =>
        Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
