using System.Text.Json.Serialization;
using AgTerm.Core.Protocol;

namespace AgTerm.Core.Model;

/// <summary>
/// Per-pane overrides of a session's background (upstream 72c1efdf). A null pane inherits
/// Session.BackgroundWatermark. Each pane decodes LOSSILY: an undecodable spec drops that pane only.
/// </summary>
public sealed record PaneBackgrounds
{
    [JsonPropertyName("left")]
    [JsonConverter(typeof(LossyWatermarkConverter))]
    public BackgroundWatermark? Left { get; init; }

    [JsonPropertyName("right")]
    [JsonConverter(typeof(LossyWatermarkConverter))]
    public BackgroundWatermark? Right { get; init; }

    [JsonPropertyName("scratch")]
    [JsonConverter(typeof(LossyWatermarkConverter))]
    public BackgroundWatermark? Scratch { get; init; }

    public BackgroundWatermark? this[StatusPane pane] => pane switch
    {
        StatusPane.Left => Left,
        StatusPane.Right => Right,
        _ => Scratch,
    };

    public PaneBackgrounds With(StatusPane pane, BackgroundWatermark? value) => pane switch
    {
        StatusPane.Left => this with { Left = value },
        StatusPane.Right => this with { Right = value },
        _ => this with { Scratch = value },
    };

    [JsonIgnore]
    public bool IsEmpty => Left is null && Right is null && Scratch is null;

    /// <summary>The persisted form: the scratch override ends with its terminal, so it is never
    /// saved; null when neither left nor right has one.</summary>
    [JsonIgnore]
    public PaneBackgrounds? Persisted => Left is null && Right is null ? null : this with { Scratch = null };
}
