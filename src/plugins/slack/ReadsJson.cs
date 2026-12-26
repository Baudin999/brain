using System.Text.Json.Serialization;

namespace Brain.Slack;

/// <summary>The JSON brain-slack's <c>search</c> and <c>fetch</c> print for brain, generated at build time, so a Native AOT build writes it too. It is untrusted Slack content.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(IReadOnlyList<FoundMessage>))]
[JsonSerializable(typeof(SlackThread))]
internal sealed partial class ReadsJson : JsonSerializerContext;
