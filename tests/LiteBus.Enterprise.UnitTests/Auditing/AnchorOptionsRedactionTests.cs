using AwesomeAssertions;
using LiteBus.Auditing.Anchors.AzureBlob;
using LiteBus.Auditing.Anchors.S3;

namespace LiteBus.Enterprise.UnitTests.Auditing;

/// <summary>
///     Verifies that anchor options never print credential values.
/// </summary>
public sealed class AnchorOptionsRedactionTests
{
    [Fact]
    public void S3_options_to_string_redacts_the_credential_pair()
    {
        var options = new S3CheckpointAnchorOptions
        {
            BucketName = "checkpoints",
            AccessKey = "access-key-value",
            SecretKey = "secret-key-value",
        };

        var text = options.ToString();

        text.Should().Contain("checkpoints");
        text.Should().Contain("***");
        text.Should().NotContain("access-key-value");
        text.Should().NotContain("secret-key-value");
    }

    [Fact]
    public void S3_options_to_string_shows_null_when_no_credentials_are_set()
    {
        var options = new S3CheckpointAnchorOptions { BucketName = "checkpoints" };

        options.ToString().Should().Contain("SecretKey = null");
    }

    [Fact]
    public void Azure_options_to_string_redacts_the_connection_string()
    {
        var options = new AzureBlobCheckpointAnchorOptions
        {
            ConnectionString =
                "DefaultEndpointsProtocol=https;AccountName=devstoreaccount1;" +
                "AccountKey=secret-account-key;BlobEndpoint=https://127.0.0.1:10000/devstoreaccount1;",
            ContainerName = "checkpoints",
        };

        var text = options.ToString();

        text.Should().Contain("checkpoints");
        text.Should().Contain("***");
        text.Should().NotContain("secret-account-key");
        text.Should().NotContain("DefaultEndpointsProtocol");
    }
}
