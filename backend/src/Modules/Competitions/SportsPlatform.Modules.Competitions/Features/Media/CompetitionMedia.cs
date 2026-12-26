using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Platform.Contracts.Media;
using SportsPlatform.Modules.Tenancy.Contracts.Entitlements;

namespace SportsPlatform.Modules.Competitions.Features.Media;

/// <summary>
/// A logo as the admin reads it (S09 D20, as a team's, S07 D15): signed URLs of its two variants, valid until
/// <c>expiresAt</c>. <c>INTERNAL</c>: the URLs are signed for the admin; public reads link the public asset route (S10-T5a).
/// </summary>
public sealed record CompetitionImageResponse(
    [property: PersonalData(PersonalDataClass.Internal)] string ThumbnailUrl,
    [property: PersonalData(PersonalDataClass.Internal)] string MediumUrl,
    [property: PersonalData(PersonalDataClass.Internal)] DateTimeOffset ExpiresAt);

/// <summary>
/// The audit metadata of a logo change: the new and the replaced asset by ID. A removal has no new asset, and the removed
/// one is <c>replacedAssetId</c>.
/// </summary>
public sealed record CompetitionImageAuditMetadata(
    [property: PersonalData(PersonalDataClass.Internal)] Guid? AssetId,
    [property: PersonalData(PersonalDataClass.Internal)] Guid? ReplacedAssetId);

/// <summary>Signs the URLs of a competition's logo for the admin reads (S09 D20).</summary>
public sealed partial class CompetitionImageUrls(IMediaAssets media, ILogger<CompetitionImageUrls> logger)
{
    /// <summary>
    /// The logo's URLs, null without one or when Platform doesn't serve both variants: logged, since a competition names
    /// only an active asset (a read racing a replacement can see the old one removed). The read still answers.
    /// </summary>
    public async Task<CompetitionImageResponse?> SignAsync(Guid competitionId, Guid? assetId, CancellationToken cancellationToken)
    {
        if (assetId is not { } id)
        {
            return null;
        }

        var thumbnail = await media.GetSignedUrlAsync(id, MediaVariant.Thumbnail, cancellationToken);
        var medium = await media.GetSignedUrlAsync(id, MediaVariant.Medium, cancellationToken);
        if (thumbnail.IsFailure || medium.IsFailure)
        {
            LogImageNotServed(competitionId, id, (thumbnail.IsFailure ? thumbnail.Error : medium.Error)!.Code);
            return null;
        }

        return new(thumbnail.Value.Url, medium.Value.Url, new[] { thumbnail.Value.ExpiresAt, medium.Value.ExpiresAt }.Min());
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Competition {CompetitionId} names logo asset {AssetId}, which Platform doesn't serve: {ErrorCode}")]
    private partial void LogImageNotServed(Guid competitionId, Guid assetId, string errorCode);
}

/// <summary>
/// What a competition's logo upload shares with Registry's (S09 D20; Competitions' own copy, AR-02): the one-file form,
/// the <c>STORAGE_GB</c> check before storing, and marking a replaced asset <c>REMOVED</c> after the competition's save.
/// </summary>
internal static partial class CompetitionMedia
{
    /// <summary>The form field that carries the file.</summary>
    public const string FileField = "file";

    /// <summary>What the logo upload's description says about the file.</summary>
    public const string LogoUploadNote =
        $"Uploads the logo as `multipart/form-data` with one file in the field `{FileField}` and nothing else " +
        "(VALIDATION_INVALID_REQUEST otherwise). The file's bytes decide its type, not the content type sent: JPEG, PNG or " +
        "WebP up to 2 MB (MEDIA_TYPE_NOT_ALLOWED, MEDIA_TOO_LARGE; no SVG), at least 64 px on the shorter side " +
        "(MEDIA_IMAGE_TOO_SMALL; an image that can't be decoded is MEDIA_IMAGE_UNREADABLE). It is stored as a public WebP " +
        "image at 160 and 640 px, transparency kept, and replaces the logo it had. At the plan's storage limit the " +
        "upload is ENTITLEMENT_QUOTA_EXCEEDED (\"Your plan allows N GB of storage.\"). ";

    /// <summary>
    /// The refusal of a form that isn't one file in <see cref="FileField"/> and nothing else (a missing or misnamed file
    /// included: the file is bound as optional).
    /// </summary>
    public static FieldRefusal? RefuseUnlessOneFile(IFormFile? file, HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var form = request.Form;
        return file is null || form.Files.Count != 1 || form.Count != 0
            ? new(CommonErrors.InvalidRequest, FileField, $"Send one file in the form field '{FileField}' and nothing else.")
            : null;
    }

    /// <summary>
    /// <c>ENTITLEMENT_QUOTA_EXCEEDED</c> ("Your plan allows N GB of storage.") when the tenant's stored bytes, in whole GB
    /// as Tenancy counts them, are at the plan's limit. No lock: two uploads at the limit may both pass.
    /// </summary>
    public static async Task<FieldRefusal?> CheckStorageAsync(
        IMediaAssets media, IEntitlements entitlements, CancellationToken cancellationToken)
    {
        var used = StorageQuota.WholeGigabytes(await media.GetStoredBytesAsync(cancellationToken));
        var quota = await entitlements.CheckQuotaAsync(StorageQuota.Code, used, cancellationToken);
        if (quota.IsSuccess)
        {
            return null;
        }

        var limit = await entitlements.GetLimitAsync(StorageQuota.Code, cancellationToken);
        return new(quota.Error, Detail: $"Your plan allows {limit} GB of storage.");
    }

    /// <summary>
    /// Marks an asset the competition no longer names <c>REMOVED</c>. The competition is saved already, so a failure
    /// doesn't fail the request: the asset stays active and unreferenced and is logged. Not cancelled with the request.
    /// </summary>
    public static async Task RemoveUnreferencedAsync(IMediaAssets media, ILogger logger, Guid assetId)
    {
        try
        {
            var removed = await media.RemoveAsync(assetId, CancellationToken.None);
            if (removed.IsFailure)
            {
                LogNotRemoved(logger, assetId, removed.Error.Code);
            }
        }
#pragma warning disable CA1031 // The competition's change is saved: any failure here is logged, not answered.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            LogRemoveFailed(logger, exception, assetId);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Media asset {AssetId}, no longer named by its competition, was not removed: {ErrorCode}")]
    private static partial void LogNotRemoved(ILogger logger, Guid assetId, string errorCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Removing media asset {AssetId}, no longer named by its competition, failed")]
    private static partial void LogRemoveFailed(ILogger logger, Exception exception, Guid assetId);
}
