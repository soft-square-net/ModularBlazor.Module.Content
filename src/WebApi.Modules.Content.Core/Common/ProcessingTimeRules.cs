using soft.square.net.WebApi.Modules.Content.Core;
namespace soft.square.net.WebApi.Modules.Content.Core.Common;

/// <summary>What a processing time may be: whole minutes, at least one, at most a year.</summary>
public static class ProcessingTimeRules
{
    public const int MaxMinutes = 365 * 24 * 60;

    public static int? Require(int? minutes) =>
        minutes is null or (>= 1 and <= MaxMinutes)
            ? minutes
            : throw new DomainException(Texts.T("A processing time is between 1 and {0} minutes.", MaxMinutes));
}
