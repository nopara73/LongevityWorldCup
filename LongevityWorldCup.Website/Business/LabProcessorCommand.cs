using System.Security.Cryptography;
using System.Text.Json;
using LongevityWorldCup.Website.Tools;
using Microsoft.Extensions.Logging.Abstractions;

namespace LongevityWorldCup.Website.Business;

// Local operator command over the existing administrator SSH channel. No web
// listener, browser credentials, checkout receipts or result tokens are involved.
internal static class LabProcessorCommand
{
    private static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false, RespectNullableAnnotations = true
    };

    internal sealed record Review(BiomarkerData Panel, List<string> ProofPics, bool ProofChecked);
    internal sealed record Request(string Action, string? Id = null, Review? Review = null,
        string? Approval = null, string? After = null);

    internal static async Task<bool> TryRunAsync(string[] args)
    {
        if (args.FirstOrDefault() != "--athlete-labs") return false;
        try
        {
            if (args.Length != 1 || !Console.IsInputRedirected || !Console.IsOutputRedirected)
                throw new InvalidOperationException();
            var request = await JsonSerializer.DeserializeAsync<Request>(Console.OpenStandardInput(), Wire)
                ?? throw new InvalidDataException();
            SQLitePCL.Batteries.Init();
            using var db = new DatabaseManager(createIfMissing: false);
            var config = request.Action == "send-approved" ? await Config.LoadAsync() : new Config();
            var confirmations = new SubmissionConfirmationStore(db);
            var labs = new LabSubmissionStore(db, TimeProvider.System, config, confirmations);
            var answer = Run(request, labs);
            await JsonSerializer.SerializeAsync(Console.OpenStandardOutput(), answer, Wire);
        }
        catch (Exception ex)
        {
            // Even parser exceptions may contain private input.
            Console.Error.WriteLine($"Lab processing failed ({ex.GetType().Name}). Check status before retrying.");
            Environment.ExitCode = 1;
        }
        return true;
    }

    internal static object Run(Request request, LabSubmissionStore labs)
    {
        if (request.Action == "list")
            return labs.Pending(request.After).Select(x => new { x.Id, x.Clock, x.ReceivedAt, x.PageCount, applied = x.Application is not null });

        if (request.Id is not { } id || !Guid.TryParseExact(id, "N", out _) || labs.ForReview(id) is not { } lab)
            return new { error = "Lab report unavailable." };

        if (request.Action == "status") return labs.Status(lab);

        if (request.Action == "archive" && lab.Application is not null && lab.Panel is not null)
            return new { lab.Id, filename = lab.Application.FolderKey + ".zip", bytes = labs.Archive(lab) };

        if (lab.Panel is not null) return new { error = "Already reviewed. Check result delivery." };
        if (request.Action == "fetch")
        {
            // The private processor receives only the evidence and identity it needs.
            var pages = Enumerable.Range(1, lab.PageCount).Select(page =>
                labs.Image(id, page) ?? throw new InvalidDataException()).ToList();
            return new { lab.Id, lab.Clock, lab.DrawDate, lab.Birth, lab.Email, lab.ReceivedAt,
                applied = lab.Application is not null, name = lab.Application?.Data.Name, paymentDue = lab.Application?.PaymentDue, pages };
        }

        if (request.Action is not ("preview" or "send-approved") || request.Review is not { } review)
            return new { error = "Invalid action or case state." };

        var error = ValidateReview(lab, review, new ApplicationImages(NullLogger.Instance),
            default, out var proofs, out var scores);
        if (error is not null) return new { error };

        // Bind approval to this case, its exact values and the final proof bytes.
        var proofHashes = proofs!.Select(p => Convert.ToHexStringLower(SHA256.HashData(p.Bytes))).ToArray();
        var preview = new { lab.Id, lab.Clock, lab.DrawDate, review.Panel, proofHashes,
            chronologicalAge = lab.AgeAtDraw, phenoAge = lab.AgeAtDraw + scores.PhenoDifference,
            bortzAge = lab.AgeAtDraw + scores.BortzDifference };
        var approval = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(preview, Wire)));
        if (request.Action == "preview") return new { preview, approval };
        if (request.Approval != approval) return new { error = "The approved case or evidence changed. Preview again." };
        if (!labs.Review(id, review.Panel, proofs!))
            return new { error = "The report changed. Check result delivery." };
        return new { lab.Id, queued = true };
    }

    private static string? ValidateReview(LabSubmission entry, Review request, ApplicationImages images,
        CancellationToken ct, out List<ApplicationImage>? pages, out SubmittedAgeDifferenceCalculator.Result result)
    {
        pages = null;
        result = default;
        var panel = request.Panel;
        var markers = entry.Pro ? BiomarkerPanelRequirements.Bortz : BiomarkerPanelRequirements.Pheno;
        if (!request.ProofChecked || panel.Date != entry.DrawDate ||
            markers.Any(m => m.Read(panel) is not double n || !double.IsFinite(n) || n < 0) ||
            (!entry.Pro && BiomarkerPanelRequirements.Bortz.Except(markers).Any(m => m.Read(panel) is not null)) ||
            BiomarkerDraws.HasExcessDifferentials(panel))
            return "Check the proof, collection date and all required biomarkers.";
        result = SubmittedAgeDifferenceCalculator.Calculate(entry.Birth, [panel], true, entry.Pro);
        if (result.PhenoDifference is null || (entry.Pro && result.BortzDifference is null))
            return "Check the biomarker values and units.";
        pages = images.ReadLabPages(request.ProofPics, ct);
        return pages is null ? "Check the reviewed proof images." : null;
    }
}
