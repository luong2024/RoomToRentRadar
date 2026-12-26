using Microsoft.Extensions.Options;
using RoomToRentRadar.Application.Options;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Adapters.Outbound.Terms;

public sealed class ConfiguredTermsProvider : ITermsProvider
{
    private readonly IOptionsMonitor<TermsOptions> _optionsMonitor;

    public ConfiguredTermsProvider(IOptionsMonitor<TermsOptions> optionsMonitor)
    {
        ArgumentNullException.ThrowIfNull(optionsMonitor);
        _optionsMonitor = optionsMonitor;
    }

    public LegalDocumentsSnapshot GetCurrentTerms()
    {
        var opts = _optionsMonitor.CurrentValue;
        var termsVersion = opts.TermsVersion.Trim();
        var privacyVersion = opts.PrivacyVersion.Trim();

        var terms = new LegalDocumentSnapshot(
            DocumentType: LegalDocumentType.TermsOfService,
            Version: termsVersion,
            EffectiveAtUtc: opts.TermsEffectiveAtUtc.ToUniversalTime(),
            Title: opts.TermsTitle.Trim(),
            Summary: opts.TermsSummary.Trim(),
            Content: opts.TermsContent,
            Url: string.IsNullOrWhiteSpace(opts.TermsUrl) ? null : opts.TermsUrl.Trim(),
            DocumentHash: TermsOptions.ComputeDocumentHash(termsVersion, opts.TermsContent));

        var privacy = new LegalDocumentSnapshot(
            DocumentType: LegalDocumentType.PrivacyPolicy,
            Version: privacyVersion,
            EffectiveAtUtc: opts.PrivacyEffectiveAtUtc.ToUniversalTime(),
            Title: opts.PrivacyTitle.Trim(),
            Summary: opts.PrivacySummary.Trim(),
            Content: opts.PrivacyContent,
            Url: string.IsNullOrWhiteSpace(opts.PrivacyUrl) ? null : opts.PrivacyUrl.Trim(),
            DocumentHash: TermsOptions.ComputeDocumentHash(privacyVersion, opts.PrivacyContent));

        return new LegalDocumentsSnapshot(terms, privacy);
    }
}
