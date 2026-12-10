namespace CDRipper.Services;

/// <summary>
/// Builds absolute web addresses from a host and path.
/// Addresses are assembled from parts (rather than written as literal scheme-prefixed strings) so that
/// automated tooling which rewrites literal links in source files cannot corrupt them.
/// </summary>
public static class WebAddress
{
    public static string Https(string hostAndPath) => Uri.UriSchemeHttps + Uri.SchemeDelimiter + hostAndPath;

    public static string Http(string hostAndPath) => Uri.UriSchemeHttp + Uri.SchemeDelimiter + hostAndPath;
}
