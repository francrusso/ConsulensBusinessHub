using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ConsulensHub.Core.Modules.Crm.Import;

public enum AcPipelineKind { Regime, ServicePlus, TaxReturn, Excluded }

/// <summary>What a deal of a regime pipeline becomes (D-124): a sale before or after the purchase.</summary>
public sealed record AcRegimeStage(OpportunityStage? OpenStage, string? ActivationStage);

/// <summary>
/// The rules of D-124 that turn ActiveCampaign pipelines and stages into opportunities, activations and cases. Names are compared
/// after <see cref="Normalize"/>, so symbols, brackets and case in AC titles ("✔ PARTITA IVA [OPERATIVA]") do not matter.
/// </summary>
/// <summary>Where a deal of a regime pipeline lands in the Hub (D-124): the same for the first import and the alignment (D-159).</summary>
public sealed record AcDealOutcome(OpportunityStage Stage, LostReason? Reason, string? LostNote, DateTimeOffset? ClosedAt, string? ActivationStage,
    bool PaidNotContinued, bool ClosedAsStale);

public static partial class AcImportMap
{
    /// <summary>
    /// Won, lost, open or closed for no movement in AC for <paramref name="staleDays"/> days (D-066); after the purchase a sale is won even when
    /// AC marked it lost (paid, activation not continued).
    /// </summary>
    public static AcDealOutcome RegimeOutcome(AcRegimeStage stage, string status, DateTimeOffset updated, DateTimeOffset now, int staleDays)
    {
        if (stage.OpenStage is { } open)
        {
            if (status == "1") return new(OpportunityStage.Won, null, null, updated, null, false, false);
            if (status == "2") return new(OpportunityStage.Lost, LostReason.Other, "Chiusa come persa in ActiveCampaign.", updated, null, false, false);
            if (updated < now.AddDays(-staleDays))
                return new(OpportunityStage.Lost, LostReason.NoAnswer,
                    $"Chiusa all'import: nessun movimento in ActiveCampaign da oltre {staleDays} giorni (D-066).", now, null, false, true);
            return new(open, null, null, null, null, false, false);
        }
        return status == "2"
            ? new(OpportunityStage.Won, null, null, updated, null, true, false)
            : new(OpportunityStage.Won, null, null, updated, stage.ActivationStage, false, false);
    }

    public static string Normalize(string? text)
    {
        var sb = new StringBuilder();
        foreach (var c in (text ?? "").ToUpperInvariant()) sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
        return Spaces().Replace(sb.ToString(), " ").Trim();
    }

    /// <summary>The pipelines imported (confirmed by the user); every other one is left in the exported archive.</summary>
    public static (AcPipelineKind Kind, TaxRegime? Regime, int? TaxYear) Classify(string? pipelineTitle)
    {
        var t = Normalize(pipelineTitle);
        if (t.Length == 0 || Regex.IsMatch(t, @"\bTEST\b")) return (AcPipelineKind.Excluded, null, null);
        if (t.StartsWith("REGIME FORFETTARIO", StringComparison.Ordinal) || t.StartsWith("FORFETTARIO ", StringComparison.Ordinal))
            return (AcPipelineKind.Regime, TaxRegime.Forfettario, null);
        if (t.StartsWith("REGIME SEMPLIFICATO", StringComparison.Ordinal)) return (AcPipelineKind.Regime, TaxRegime.Semplificato, null);
        if (t.StartsWith("REGIME ORDINARIO", StringComparison.Ordinal)) return (AcPipelineKind.Regime, TaxRegime.Ordinario, null);
        if (t.Contains("SERVIZI PLUS", StringComparison.Ordinal)) return (AcPipelineKind.ServicePlus, null, null);
        if (t.StartsWith("DICHIARAZIONE DEI REDDITI", StringComparison.Ordinal))
        {
            // "DICHIARAZIONE DEI REDDITI 2026 (redditi 2025)": the income year is the last one named; with only the campaign year, the one before.
            var years = Year().Matches(t).Select(m => int.Parse(m.Value, CultureInfo.InvariantCulture)).ToList();
            int? year = years.Count switch { 0 => null, 1 => years[0] - 1, _ => years[^1] };
            return (AcPipelineKind.TaxReturn, null, year);
        }
        return (AcPipelineKind.Excluded, null, null);
    }

    /// <summary>Stages of the regime pipelines: before the purchase an open stage, after it the activation stage (D-124). Null: unknown.</summary>
    public static AcRegimeStage? RegimeStage(string? stageTitle) => Normalize(stageTitle) switch
    {
        "LEAD DA CONTATTARE" => new(OpportunityStage.ToContact, null),
        "IN CONTATTO" or "FOLLOW UP" => new(OpportunityStage.InContact, null),
        "ABBONAMENTO ACQUISTATO" => new(null, "Affidamento"),
        "CAMBIO COMMERCIALISTA IN CORSO" => new(null, "Cambio commercialista"),
        "APERTURA PARTITA IVA IN CORSO" => new(null, "Apertura P.IVA"),
        "PARTITA IVA APERTA DELEGHE" => new(null, "Deleghe"),
        "PARTITA IVA OPERATIVA" or "CAMBIO COMMERCIALISTA EFFETTUATO" => new(null, "Operativo"),
        _ => null,
    };

    /// <summary>An AC stage of a case pipeline matches the Hub stage with the same name ("DICHIARAZIONE EVASA" also matches "Evasa").</summary>
    public static bool SameStage(string? acStage, string hubStage)
    {
        var ac = Normalize(acStage);
        var hub = Normalize(hubStage);
        return ac == hub || ac == "DICHIARAZIONE " + hub;
    }

    /// <summary>AC deal values are in cents ("29700" = 297,00 €); above the Hub limit the value is left out.</summary>
    public static decimal? Value(string? cents) =>
        long.TryParse(cents, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v > 0 && v <= 100_000_000 ? v / 100m : null;

    /// <summary>Note text as plain text: the API sends HTML-escaped text, sometimes with tags.</summary>
    public static string NoteText(string? html)
    {
        var text = BreakTags().Replace(html ?? "", "\n");
        text = Tags().Replace(text, "");
        text = WebUtility.HtmlDecode(WebUtility.HtmlDecode(text)).Replace("\r", "");
        return BlankLines().Replace(text, "\n\n").Trim();
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
    [GeneratedRegex(@"\b(19|20)\d{2}\b")]
    private static partial Regex Year();
    [GeneratedRegex(@"<\s*(br|/p|/div|/li)\s*/?\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex BreakTags();
    [GeneratedRegex(@"<[^>]{1,200}>")]
    private static partial Regex Tags();
    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex BlankLines();
}
