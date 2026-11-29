using System.Globalization;
using Vocabula.Resources;

namespace Vocabula.Ai.Extraction;

/// <summary>Term extraction's words for the person, shared by the Extract workspace and the Assistant's tools (#16).</summary>
public static class ExtractionTexts
{
    /// <summary>A step's name, for reports.</summary>
    public static string StepName(ExtractionStep step) => step switch
    {
        ExtractionStep.Candidates => Strings.Ex_StepCandidates,
        ExtractionStep.Targets => Strings.Ex_StepTargets,
        ExtractionStep.BaseForms => Strings.Ex_StepBaseForms,
        _ => Strings.Ex_StepDefinitions,
    };

    /// <summary>
    /// An estimate in words: requests and tokens for all the steps, with the cost where the model has a price, or that
    /// it stays on this computer; "statistics only" when there is none.
    /// </summary>
    public static string Estimate(IReadOnlyList<StepEstimate> estimates, AssistantSettings settings)
    {
        if (estimates.Count == 0 || estimates.All(e => e.Requests == 0)) return Strings.Ex_EstimateNone;
        var text = string.Format(CultureInfo.CurrentCulture, Strings.Ex_Estimate, estimates.Sum(e => e.Requests),
            estimates.Sum(e => e.InputTokens), estimates.Sum(e => e.OutputTokens));
        if (settings.IsLocal) return text + " · " + Strings.Ex_EstimateLocal;
        return estimates.All(e => e.Cost is not null)
            ? text + " · " + string.Format(CultureInfo.CurrentCulture, Strings.Ex_EstimateCost, TokenCost.Amount(estimates.Sum(e => e.Cost!.Value), settings.Currency))
            : text;
    }

    /// <summary>A step's report: requests, answers, and answers left out as not in the text.</summary>
    public static string Report(StepReport r) =>
        string.Format(CultureInfo.CurrentCulture, Strings.Ex_Report, StepName(r.Step), r.Requests, r.Answers, r.Dropped);
}
