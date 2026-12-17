using System.Text.Json.Serialization;

namespace SportsPlatform.Modules.SportsConfiguration.Contracts.Parameters;

/// <summary>A parameter's type, as the files write it (<c>int</c>, <c>bool</c>, <c>enum</c>, <c>list</c>, <c>date</c>).</summary>
public enum ParameterType
{
    /// <summary>A whole number within the parameter's <c>min</c> and <c>max</c>.</summary>
    [JsonStringEnumMemberName("int")]
    Number,

    [JsonStringEnumMemberName("bool")]
    Flag,

    /// <summary>One of the parameter's <c>values</c>.</summary>
    [JsonStringEnumMemberName("enum")]
    Choice,

    /// <summary>
    /// An ordered list of distinct codes, each one of the parameter's <c>values</c> (a ruleset template's tiebreakers;
    /// formats have none).
    /// </summary>
    [JsonStringEnumMemberName("list")]
    List,

    /// <summary>A day, written as an ISO date (<c>2027-01-01</c>); ruleset templates only (S09 D12).</summary>
    [JsonStringEnumMemberName("date")]
    Date,
}
