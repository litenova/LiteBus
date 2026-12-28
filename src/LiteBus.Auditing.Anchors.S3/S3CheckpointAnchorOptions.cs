using System;

namespace LiteBus.Auditing.Anchors.S3;

/// <summary>
///     Connection and layout settings for the S3 checkpoint anchor.
/// </summary>
/// <remarks>
///     The bucket, its region, and any bucket-level retention lock are deployment concerns owned by the
///     application and its infrastructure. This package owns only the publisher that writes checkpoint objects and the
///     source that reads them back. The application sets these values through the configuration action on
///     <c>AuditHashChainBuilder.PublishCheckpointsToS3</c>, which validates them before the anchor registers.
/// </remarks>
public sealed record S3CheckpointAnchorOptions
{
    /// <summary>
    ///     Bucket holding checkpoint objects. The bucket is created with the first published checkpoint.
    /// </summary>
    /// <value>
    ///     Required. No default; the property must be set before the options are used.
    /// </value>
    public required string BucketName { get; set; }

    /// <summary>
    ///     Object key prefix checkpoint objects are written under.
    /// </summary>
    /// <value>
    ///     The prefix with a trailing slash appended when missing. Empty by default, which writes checkpoints at the
    ///     bucket root.
    /// </value>
    public string KeyPrefix { get; set; } = "";

    /// <summary>
    ///     Optional AWS region system name such as <c>us-east-1</c>.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default. When both this property and <see cref="ServiceUrl" /> are
    ///     <see langword="null" />, the AWS SDK resolves the region from the environment.
    /// </value>
    /// <remarks>
    ///     When both <see cref="Region" /> and <see cref="ServiceUrl" /> are <see langword="null" />, the AWS SDK
    ///     resolves the region from environment variables, the shared configuration file, or instance metadata.
    ///     When <see cref="ServiceUrl" /> is set, the service URL takes precedence and no AWS region resolution
    ///     is required.
    /// </remarks>
    public string? Region { get; set; }

    /// <summary>
    ///     Optional service URL used for S3-compatible stores such as MinIO or custom endpoints.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default. When set, the service URL takes precedence and no AWS region
    ///     resolution is required.
    /// </value>
    public string? ServiceUrl { get; set; }

    /// <summary>
    ///     Optional access key used when explicit credentials are required.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default. Supply both this property and <see cref="SecretKey" /> for explicit
    ///     credentials, or neither property for SDK-resolved credentials.
    /// </value>
    public string? AccessKey { get; set; }

    /// <summary>
    ///     Optional secret key used when explicit credentials are required.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default. Supply both this property and <see cref="AccessKey" /> for explicit
    ///     credentials, or neither property for SDK-resolved credentials.
    /// </value>
    public string? SecretKey { get; set; }

    /// <summary>
    ///     Whether object requests use path-style addressing.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> when keys are addressed as a path below the endpoint, which most S3-compatible
    ///     stores require; otherwise, <see langword="false" /> for virtual-hosted style. The default is
    ///     <see langword="false" />.
    /// </value>
    public bool ForcePathStyle { get; set; }

    /// <summary>
    ///     Object Lock retention mode applied to every published checkpoint object.
    /// </summary>
    /// <value>
    ///     The retention mode, or <see langword="null" /> when published objects carry no retention. The default is
    ///     <see langword="null" />.
    /// </value>
    /// <remarks>
    ///     Retention requires a bucket with Object Lock enabled. Buckets this package creates carry Object Lock when
    ///     a mode is configured; a bucket provisioned without it rejects retained writes.
    /// </remarks>
    public S3CheckpointRetentionMode? RetentionMode { get; set; }

    /// <summary>
    ///     Duration Object Lock retention protects a checkpoint object after it is written.
    /// </summary>
    /// <value>
    ///     The retention counted from each publish, or <see langword="null" /> when published objects carry no
    ///     retention. The default is <see langword="null" />.
    /// </value>
    public TimeSpan? RetentionPeriod { get; set; }

    /// <summary>
    ///     Returns these options as a string with credential values redacted.
    /// </summary>
    /// <returns>
    ///     A string naming the non-secret settings, with <see cref="AccessKey" /> and <see cref="SecretKey" />
    ///     replaced by a redaction marker when set.
    /// </returns>
    public override string ToString()
    {
        var retentionMode = RetentionMode?.ToString() ?? "null";
        var retentionPeriod = RetentionPeriod?.ToString() ?? "null";
        var accessKey = AccessKey is null ? "null" : "***";
        var secretKey = SecretKey is null ? "null" : "***";
        var region = Region ?? "null";
        var serviceUrl = ServiceUrl ?? "null";

        return $"S3CheckpointAnchorOptions {{ BucketName = {BucketName}, KeyPrefix = {KeyPrefix}, Region = {region}, " +
            $"ServiceUrl = {serviceUrl}, AccessKey = {accessKey}, SecretKey = {secretKey}, " +
            $"ForcePathStyle = {ForcePathStyle}, RetentionMode = {retentionMode}, RetentionPeriod = {retentionPeriod} }}";
    }
}
