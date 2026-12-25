namespace Noetrum.Host;

public sealed class ApiDocsOptions
{
    public const string SectionName = "ApiDocs";

    /// <summary>Serves the OpenAPI document and the Scalar reference UI anonymously. Off unless enabled.</summary>
    public bool Enabled { get; set; }
}
