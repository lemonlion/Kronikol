using Kronikol.Tracking;

namespace Kronikol.ReqNRoll;

/// <summary>
/// Allows manual override of diagram generation settings for specific Reqnroll tests.
/// </summary>
public static class TrackingDiagramOverride
{
    public static void StartOverride(string? plantUml = null)
    {
        DefaultTrackingDiagramOverride.StartOverride(GetTestId(), plantUml);
    }

    public static void EndOverride(string? plantUml = null)
    {
        DefaultTrackingDiagramOverride.EndOverride(GetTestId(), plantUml);
    }

    public static void InsertPlantUml(string plantUml)
    {
        DefaultTrackingDiagramOverride.InsertPlantUml(GetTestId(), plantUml);
    }

    public static void InsertTestDelimiter(string testIdentifier)
    {
        DefaultTrackingDiagramOverride.InsertTestDelimiter(GetTestId(), testIdentifier);
    }

    public static void StartAction()
    {
        DefaultTrackingDiagramOverride.StartAction(GetTestId());
    }

    public static void StartSetup()
    {
        DefaultTrackingDiagramOverride.StartSetup(GetTestId());
    }

    private static string GetTestId() =>
        CallersFlow.Ask(() => ReqNRollTestContext.CurrentTestInfo?.Id)
        ?? throw new InvalidOperationException("No ReqNRoll scenario is currently executing.");
}