namespace CDRipper.Services;

/// <summary>Builds absolute web addresses from a host and path.</summary>
public static class WebAddress
{
    public static string Https(string hostAndPath) => Uri.UriSchemeHttps + Uri.SchemeDelimiter + hostAndPath;

    public static string Http(string hostAndPath) => Uri.UriSchemeHttp + Uri.SchemeDelimiter + hostAndPath;
}
