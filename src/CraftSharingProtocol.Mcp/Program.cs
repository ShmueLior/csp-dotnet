using CraftSharingProtocol.Spec;

namespace CraftSharingProtocol.Mcp;

internal static class Program
{
    internal const string NotImplementedMessage =
        "craft-sharing-mcp (CSP " + CspSpecification.Version + "): not implemented yet.";

    private static int Main()
    {
        Console.Error.WriteLine(NotImplementedMessage);
        return 1;
    }
}
