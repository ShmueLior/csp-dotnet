using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using CraftSharingProtocol.Transport;

namespace CraftSharingProtocol.Tests.Transport;

/// <summary>
/// A fake stdio backend. The test assembly re-launches itself with <see cref="ModeVariable"/> set,
/// so real process tests need no extra project, script or shell.
/// </summary>
internal static class FakeBackend
{
    public const string ModeVariable = "CRAFT_SHARING_PROTOCOL_TESTS_FAKE_BACKEND";

    [ModuleInitializer]
    internal static void RunIfRequested()
    {
        if (Environment.GetEnvironmentVariable(ModeVariable) == "1")
        {
            Environment.Exit(Run());
        }
    }

    public static StdioTransportOptions Options(params string[] arguments)
    {
        var processPath = Environment.ProcessPath ?? throw new InvalidOperationException("No process path.");
        var options = new StdioTransportOptions(processPath);
        var host = Path.GetFileNameWithoutExtension(processPath);
        if (string.Equals(host, "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            options.Arguments.Add(typeof(FakeBackend).Assembly.Location);
        }

        foreach (var argument in arguments)
        {
            options.Arguments.Add(argument);
        }

        options.Environment[ModeVariable] = "1";
        return options;
    }

    private static int Run()
    {
        var arguments = Environment.GetCommandLineArgs().Skip(1)
            .Where(a => !a.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        using var output = Console.OpenStandardOutput();
        using var error = Console.OpenStandardError();
        string? line;
        while ((line = input.ReadLine()) is not null)
        {
            var request = JsonNode.Parse(line)!.AsObject();
            var id = request["id"]!.GetValue<long>();
            var parameters = request["params"];
            switch (request["method"]!.GetValue<string>())
            {
                case "echo":
                    Respond(output, id, parameters?.DeepClone());
                    break;
                case "args":
                    Respond(output, id, new JsonArray([.. arguments.Select(a => (JsonNode?)JsonValue.Create(a))]));
                    break;
                case "stderr":
                    var chunk = Encoding.ASCII.GetBytes(new string('x', 4096));
                    for (var total = parameters!["bytes"]!.GetValue<int>(); total > 0; total -= chunk.Length)
                    {
                        error.Write(chunk, 0, Math.Min(chunk.Length, total));
                    }

                    error.Write("END-OF-FLOOD"u8);
                    error.Flush();
                    Respond(output, id, "ok");
                    break;
                case "crash":
                    error.Write("fatal: boom\n"u8);
                    error.Flush();
                    return 42;
                case "oversize":
                    output.Write(Encoding.ASCII.GetBytes(new string('a', parameters!["bytes"]!.GetValue<int>()) + "\n"));
                    output.Flush();
                    break;
                default:
                    return 2;
            }
        }

        return 0;
    }

    private static void Respond(Stream output, long id, JsonNode? result)
    {
        var response = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };
        output.Write(Encoding.UTF8.GetBytes(response.ToJsonString() + "\n"));
        output.Flush();
    }
}
