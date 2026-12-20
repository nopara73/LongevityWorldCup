using System.Text.Json;
using System.Text.Json.Nodes;

namespace LongevityWorldCup.Website.ChatGpt;

internal static class McpDiscovery
{
    internal const string CatalogPath = "/.well-known/ai-catalog.json";
    internal const string CardPath = PluginHost.McpPath + "/server-card";
    internal const string ManifestPath = "/server.json";
    internal const string WellKnownPath = "/.well-known/mcp.json";
    internal const string CardType = "application/mcp-server-card+json";
    internal const string CatalogType = "application/ai-catalog+json";
    internal static readonly string Manifest, Card, Catalog, Version, RegistryName;

    static McpDiscovery()
    {
        using var reader = new StreamReader(typeof(McpDiscovery).Assembly.GetManifestResourceStream("server.json")!);
        Manifest = reader.ReadToEnd();
        var server = JsonNode.Parse(Manifest)!.AsObject();
        Version = server["version"]!.GetValue<string>();
        RegistryName = server["name"]!.GetValue<string>();

        // The experimental MCP Server Card shares the registry's remote metadata,
        // but has its own schema and must not advertise local installation packages.
        server.Remove("packages");
        server["$schema"] = "https://static.modelcontextprotocol.io/schemas/v1/server-card.schema.json";
        Card = server.ToJsonString();
        Catalog = JsonSerializer.Serialize(new
        {
            specVersion = "1.0",
            entries = new[] { new
            {
                identifier = $"urn:air:{new Uri(PluginHost.Site).Host}:mcp:{PluginHost.ServerName}",
                type = CardType, url = PluginHost.Site + CardPath
            } }
        });
    }
}
