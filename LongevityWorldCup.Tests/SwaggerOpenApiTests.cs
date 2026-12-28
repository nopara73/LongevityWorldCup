using System.Net;
using System.Text.Json;
using LongevityWorldCup.Website;
using LongevityWorldCup.Website.Business;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace LongevityWorldCup.Tests;


[Collection(HttpTestCollections.ReadOnly)]
public sealed class SwaggerOpenApiTests(TestWebApplicationFactory sharedFactory)
{
    private static readonly string[] PublicPaths =
    [
        "/api/events",
        "/api/data/athletes",
        "/api/data/flags",
        "/api/data/divisions",
        "/api/data/pheno-age",
        "/api/data/bortz-age",
        "/api/data/hypothetical-rank"
    ];

    private static readonly string[] PrivatePaths =
    [
        "/api/Application/application",
        "/api/Home/subscribe",
        "/api/custom-events",
        "/api/custom-event-preview/image",
        "/api/Guess/athlete-age"
    ];

    [Fact]
    public async Task SwaggerJson_IncludesOnlyPublicDataEndpoints()
    {
        using var document = await LoadSwaggerDocumentAsync();
        var paths = document.RootElement.GetProperty("paths");

        foreach (var path in PublicPaths)
        {
            Assert.True(paths.TryGetProperty(path, out _), $"Missing public path {path}.");
        }

        foreach (var path in PrivatePaths)
        {
            Assert.False(paths.TryGetProperty(path, out _), $"Private path {path} should not be documented.");
        }
    }

    [Fact]
    public async Task SwaggerJson_DeclaresNoAuthRequirement()
    {
        using var document = await LoadSwaggerDocumentAsync();
        var root = document.RootElement;

        Assert.True(root.TryGetProperty("security", out var security));
        Assert.Equal(JsonValueKind.Array, security.ValueKind);
        Assert.Equal(1, security.GetArrayLength());
        Assert.Empty(security[0].EnumerateObject());

        if (root.TryGetProperty("components", out var components))
        {
            Assert.False(components.TryGetProperty("securitySchemes", out _));
        }

        foreach (var operation in EnumerateOperations(root.GetProperty("paths")))
        {
            Assert.False(operation.TryGetProperty("security", out _));
        }
    }

    [Fact]
    public async Task SwaggerJson_DocumentsHypotheticalRankRequestAndResponse()
    {
        using var document = await LoadSwaggerDocumentAsync();
        var paths = document.RootElement.GetProperty("paths");
        var operation = paths.GetProperty("/api/data/hypothetical-rank").GetProperty("post");

        Assert.Equal("Preview a hypothetical Ultimate League rank", operation.GetProperty("summary").GetString());
        Assert.Equal("previewHypotheticalRank", operation.GetProperty("operationId").GetString());
        var rankDescription = operation.GetProperty("description").GetString();
        Assert.Contains("Pheno Age", rankDescription);
        Assert.Contains("Bortz Age", rankDescription);
        Assert.Contains("Set the request's `biologicalAge` to the selected calculator's `biologicalAge` result", rankDescription);

        var phenoDescription = paths.GetProperty("/api/data/pheno-age").GetProperty("post").GetProperty("description").GetString();
        Assert.Contains("pass the response's `biologicalAge` as the rank request's `biologicalAge`", phenoDescription);
        Assert.Contains("`biologicalAgeDifference` is biological age minus chronological age", phenoDescription);

        var requestSchema = operation
            .GetProperty("requestBody")
            .GetProperty("content")
            .GetProperty("application/json")
            .GetProperty("schema");
        AssertSchemaReferences(requestSchema, "HypotheticalRankRequest");
        Assert.Equal("pheno", document.RootElement
            .GetProperty("components").GetProperty("schemas").GetProperty("HypotheticalRankRequest")
            .GetProperty("example").GetProperty("calculator").GetString());
        Assert.Equal("pheno", operation
            .GetProperty("requestBody")
            .GetProperty("content")
            .GetProperty("application/json")
            .GetProperty("example")
            .GetProperty("calculator")
            .GetString());

        var responseSchema = operation
            .GetProperty("responses")
            .GetProperty("200")
            .GetProperty("content")
            .GetProperty("application/json")
            .GetProperty("schema");
        AssertSchemaReferences(responseSchema, "HypotheticalRankResult");
        Assert.Equal("Ultimate League", operation
            .GetProperty("responses")
            .GetProperty("200")
            .GetProperty("content")
            .GetProperty("application/json")
            .GetProperty("example")
            .GetProperty("leagueName")
            .GetString());
        var badRequestMediaType = operation
            .GetProperty("responses")
            .GetProperty("400")
            .GetProperty("content")
            .GetProperty("application/json");
        Assert.Equal("Calculator must be pheno or bortz.", badRequestMediaType
            .GetProperty("example")
            .GetProperty("message")
            .GetString());
        Assert.Equal(2, badRequestMediaType
            .GetProperty("schema")
            .GetProperty("oneOf")
            .GetArrayLength());
    }

    [Fact]
    public async Task SwaggerJson_DocumentsAthletesAsArray()
    {
        using var document = await LoadSwaggerDocumentAsync();
        var responseMediaType = document.RootElement
            .GetProperty("paths")
            .GetProperty("/api/data/athletes")
            .GetProperty("get")
            .GetProperty("responses")
            .GetProperty("200")
            .GetProperty("content")
            .GetProperty("application/json");
        var schema = responseMediaType.GetProperty("schema");

        Assert.Equal("array", schema.GetProperty("type").GetString());
        AssertSchemaReferences(schema.GetProperty("items"), "PublicAthleteApiDocument");

        var example = responseMediaType.GetProperty("example")[0];
        const string profileImageId = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        Assert.Equal(profileImageId, example.GetProperty("ProfileImageId").GetString());
        Assert.Equal(
            $"/generated/profiles/athletes/example_athlete_{profileImageId}.webp?v={profileImageId}",
            example.GetProperty("ProfilePic").GetString());
        Assert.Equal(
            $"/generated/thumbs/athletes/example_athlete_thumb_sm_{profileImageId}.webp?v={profileImageId}",
            example.GetProperty("ProfilePicThumb").GetString());
        Assert.Equal(
            $"/generated/thumbs/athletes/example_athlete_thumb_md_{profileImageId}.webp?v={profileImageId}",
            example.GetProperty("ProfilePicLeaderboardThumb").GetString());

        var operation = document.RootElement
            .GetProperty("paths")
            .GetProperty("/api/data/athletes")
            .GetProperty("get");
        Assert.Equal("List public longevity athlete data", operation.GetProperty("summary").GetString());
        Assert.Equal("listAthletes", operation.GetProperty("operationId").GetString());
        Assert.True(operation
            .GetProperty("responses")
            .GetProperty("200")
            .GetProperty("content")
            .GetProperty("application/json")
            .TryGetProperty("example", out _));
    }

    [Fact]
    public async Task SwaggerJson_DocumentsAllPublicOperationsWithDescriptionsAndExamples()
    {
        using var document = await LoadSwaggerDocumentAsync();
        var paths = document.RootElement.GetProperty("paths");

        AssertOperationDocumented(paths.GetProperty("/api/data/flags").GetProperty("get"), "listFlags", "List selectable flags");
        AssertOperationDocumented(paths.GetProperty("/api/data/divisions").GetProperty("get"), "listDivisions", "List competition divisions");
        AssertOperationDocumented(paths.GetProperty("/api/data/athletes").GetProperty("get"), "listAthletes", "List public longevity athlete data");
        AssertOperationDocumented(paths.GetProperty("/api/events").GetProperty("get"), "listEvents", "List public competition Events");
        AssertOperationDocumented(paths.GetProperty("/api/data/pheno-age").GetProperty("post"), "calculatePhenoAge", "Calculate Pheno Age");
        AssertOperationDocumented(paths.GetProperty("/api/data/bortz-age").GetProperty("post"), "calculateBortzAge", "Calculate Bortz Age");
        AssertOperationDocumented(paths.GetProperty("/api/data/hypothetical-rank").GetProperty("post"), "previewHypotheticalRank", "Preview a hypothetical Ultimate League rank");
    }

    [Fact]
    public async Task SwaggerJson_DocumentsCompleteEventContract()
    {
        using var document = await LoadSwaggerDocumentAsync();
        var operation = document.RootElement.GetProperty("paths").GetProperty("/api/events").GetProperty("get");
        var description = operation.GetProperty("description").GetString()!;
        Assert.Contains("profile-only", description);
        Assert.Contains("Social-only and hidden Events", description);
        Assert.Contains("No authentication, pagination, query filters, or implicit result limit", description);
        Assert.Contains("first observed public announcement", description);
        Assert.Contains("older publication dates remain unknown", description);
        Assert.Contains("[mention](athlete_slug)", description);
        Assert.Contains("biological minus chronological age; lower is better", description);
        Assert.Contains("omitted when no artwork is configured", description);

        var media = operation.GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty("application/json");
        Assert.Equal("array", media.GetProperty("schema").GetProperty("type").GetString());
        AssertSchemaReferences(media.GetProperty("schema").GetProperty("items"), "PublicEventApiDocument");

        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        var eventSchema = schemas.GetProperty("PublicEventApiDocument");
        var properties = eventSchema.GetProperty("properties");
        string[] fields = ["Id", "Type", "Text", "OccurredAt", "Relevance", "VisibleOnWebsite"];
        Assert.Equal(fields.Append("Artwork").Append("Restorations").Append("ArticlePath").Append("MediaUrl").Order(), properties.EnumerateObject().Select(p => p.Name).Order());
        var changes = properties.GetProperty("Restorations");
        Assert.Equal("array", changes.GetProperty("type").GetString());
        AssertSchemaReferences(changes.GetProperty("items"), "Restoration");
        Assert.Equal(fields.Order(), eventSchema.GetProperty("required").EnumerateArray().Select(p => p.GetString()!).Order());
        Assert.Equal("string", properties.GetProperty("Id").GetProperty("type").GetString());
        Assert.Equal("string", properties.GetProperty("Text").GetProperty("type").GetString());
        Assert.Equal("date-time", properties.GetProperty("OccurredAt").GetProperty("format").GetString());
        Assert.Equal("number", properties.GetProperty("Relevance").GetProperty("type").GetString());
        Assert.Equal("boolean", properties.GetProperty("VisibleOnWebsite").GetProperty("type").GetString());
        AssertSchemaReferences(properties.GetProperty("Type"), "EventType");
        AssertSchemaReferences(properties.GetProperty("Artwork"), "PublicEventArtworkDocument");
        foreach (var field in fields)
        {
            var fieldSchema = field == "Type" ? schemas.GetProperty("EventType") : properties.GetProperty(field);
            Assert.False(string.IsNullOrWhiteSpace(fieldSchema.GetProperty("description").GetString()));
        }

        var artworkSchema = schemas.GetProperty("PublicEventArtworkDocument");
        var artworkProperties = artworkSchema.GetProperty("properties");
        string[] artworkFields = ["ImageUrl", "AltText", "LinkUrl"];
        Assert.Equal(artworkFields.Order(), artworkProperties.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal(artworkFields.Order(), artworkSchema.GetProperty("required").EnumerateArray().Select(p => p.GetString()!).Order());
        foreach (var field in artworkFields)
        {
            var fieldSchema = artworkProperties.GetProperty(field);
            Assert.Equal("string", fieldSchema.GetProperty("type").GetString());
            Assert.False(string.IsNullOrWhiteSpace(fieldSchema.GetProperty("description").GetString()));
            Assert.False(fieldSchema.TryGetProperty("nullable", out var nullable) && nullable.GetBoolean());
        }

        var typeSchema = schemas.GetProperty("EventType");
        var types = Enum.GetValues<EventType>();
        Assert.Equal("integer", typeSchema.GetProperty("type").GetString());
        Assert.Equal(types.Select(t => (int)t), typeSchema.GetProperty("enum").EnumerateArray().Select(t => t.GetInt32()));
        var examples = media.GetProperty("example").EnumerateArray().ToArray();
        Assert.Equal(types.Select(t => (int)t).Order(), examples.Select(e => e.GetProperty("Type").GetInt32()).Order());
        Assert.Equal(examples.Select(e => e.GetProperty("OccurredAt").GetDateTime()).OrderDescending(),
            examples.Select(e => e.GetProperty("OccurredAt").GetDateTime()));
        foreach (var type in types)
        {
            Assert.Contains($"| {(int)type} | {type} |", description);
            Assert.Contains($"{(int)type} = {type}", typeSchema.GetProperty("description").GetString());
        }
        foreach (var example in examples)
        {
            var expectedFields = example.GetProperty("Type").GetInt32() == (int)EventType.CustomEvent
                ? fields.Append("Artwork").Append("ArticlePath") : fields;
            Assert.Equal(expectedFields.Order(), example.EnumerateObject().Select(p => p.Name).Order());
            Assert.True(example.GetProperty("VisibleOnWebsite").GetBoolean());
            Assert.Equal(DateTimeKind.Utc, example.GetProperty("OccurredAt").GetDateTime().Kind);
        }

        var artworkExample = examples.Single(e => e.GetProperty("Type").GetInt32() == (int)EventType.CustomEvent)
            .GetProperty("Artwork");
        Assert.Equal(artworkFields.Order(), artworkExample.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal("https://longevityworldcup.com/assets/social/crossfit-vs-hyrox.png", artworkExample.GetProperty("ImageUrl").GetString());
        Assert.Equal("https://nopara73.medium.com/crossfit-vs-hyrox-4d151061c611", artworkExample.GetProperty("LinkUrl").GetString());
        Assert.False(string.IsNullOrWhiteSpace(artworkExample.GetProperty("AltText").GetString()));
    }

    [Fact]
    public async Task SwaggerJson_DocumentsBiologicalAgingClockCalculationRequestsAndResponses()
    {
        using var document = await LoadSwaggerDocumentAsync();
        var paths = document.RootElement.GetProperty("paths");

        AssertCalculationOperation(
            paths.GetProperty("/api/data/pheno-age").GetProperty("post"),
            "PhenoAgeCalculationRequest",
            "PhenoAgeCalculationResult",
            "biologicalAgeDifference");
        AssertCalculationOperation(
            paths.GetProperty("/api/data/bortz-age").GetProperty("post"),
            "BortzAgeCalculationRequest",
            "BortzAgeCalculationResult",
            "biologicalAgeAcceleration");

        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        Assert.Contains("Pheno Age result", schemas.GetProperty("PhenoAgeCalculationResult").GetProperty("description").GetString());
        Assert.Contains("Bortz Age result", schemas.GetProperty("BortzAgeCalculationResult").GetProperty("description").GetString());
    }

    [Fact]
    public async Task SwaggerJson_DocumentsProductionServerAndPublicInfo()
    {
        using var document = await LoadSwaggerDocumentAsync();
        var root = document.RootElement;

        Assert.Equal("https://longevityworldcup.com", root
            .GetProperty("servers")[0]
            .GetProperty("url")
            .GetString());
        var description = root.GetProperty("info").GetProperty("description").GetString();
        Assert.Contains("no-auth", description);
        Assert.Contains("Access for every documented endpoint", description);
        Assert.Contains("Auth: No", description);
        Assert.Contains("HTTPS: Yes", description);
        Assert.Contains("CORS: Yes", description);
        Assert.Equal("https://longevityworldcup.com/", root
            .GetProperty("info")
            .GetProperty("contact")
            .GetProperty("url")
            .GetString());
    }

    [Fact]
    public async Task SwaggerJson_UsesLiveAthletePropertyNamesInSchema()
    {
        using var document = await LoadSwaggerDocumentAsync();
        var athleteSchema = document.RootElement
            .GetProperty("components")
            .GetProperty("schemas")
            .GetProperty("PublicAthleteApiDocument");
        var athleteProperties = athleteSchema.GetProperty("properties");

        Assert.Contains("hydrated public longevity athlete record", athleteSchema.GetProperty("description").GetString());
        Assert.True(athleteProperties.TryGetProperty("Name", out _));
        Assert.True(athleteProperties.TryGetProperty("AthleteSlug", out _));
        Assert.True(athleteProperties.TryGetProperty("ProfileImageId", out var profileImageId));
        Assert.Contains("SHA-256 content identity", profileImageId.GetProperty("description").GetString());
        Assert.True(athleteProperties.TryGetProperty("Biomarkers", out _));
        Assert.False(athleteProperties.TryGetProperty("name", out _));
        Assert.False(athleteProperties.TryGetProperty("athleteSlug", out _));

        var biomarkerSchema = document.RootElement
            .GetProperty("components")
            .GetProperty("schemas")
            .GetProperty("PublicBiomarkerRecordApiDocument");
        Assert.Contains("Pheno Age-only records", biomarkerSchema.GetProperty("description").GetString());

        var errorSchema = document.RootElement
            .GetProperty("components")
            .GetProperty("schemas")
            .GetProperty("PublicDataErrorResponse");
        Assert.True(errorSchema.GetProperty("properties").TryGetProperty("message", out _));
    }

    [Fact]
    public async Task SwaggerUi_Loads()
    {
        var factory = sharedFactory;
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync("/swagger");

        Assert.True(
            response.StatusCode is HttpStatusCode.OK or HttpStatusCode.MovedPermanently or HttpStatusCode.Redirect,
            $"Unexpected /swagger status code: {(int)response.StatusCode} {response.StatusCode}.");
    }

    [Fact]
    public async Task SwaggerUiMobileCss_PreservesExpandedModelToggle()
    {
        var factory = sharedFactory;
        using var client = factory.CreateClient();

        var css = await client.GetStringAsync("/css/swagger-ui-mobile.css");

        Assert.Contains(".model-container .model-box-control:not(table *) > span:last-child:not(.model-toggle)", css);
        Assert.DoesNotContain(".swagger-ui .model-box-control > span:last-child", css);
    }

    [Fact]
    public async Task SwaggerUiMobileCss_PreservesResponseMediaTypeControls()
    {
        var factory = sharedFactory;
        using var client = factory.CreateClient();

        var css = await client.GetStringAsync("/css/swagger-ui-mobile.css");

        Assert.Contains(".swagger-ui .responses-inner", css);
        Assert.Contains(".swagger-ui .responses-table .response-col_status", css);
        Assert.Contains(".swagger-ui .responses-table .response-col_links", css);
        Assert.Contains(".swagger-ui .content-type-wrapper select.content-type", css);
        Assert.Contains("width: min(100%, 11rem);", css);
    }

    private async Task<JsonDocument> LoadSwaggerDocumentAsync()
    {
        using var client = sharedFactory.CreateClient();
        using var stream = await client.GetStreamAsync("/swagger/v1/swagger.json");
        return await JsonDocument.ParseAsync(stream);
    }

    private static IEnumerable<JsonElement> EnumerateOperations(JsonElement paths)
    {
        foreach (var path in paths.EnumerateObject())
        {
            foreach (var method in path.Value.EnumerateObject())
            {
                yield return method.Value;
            }
        }
    }

    private static void AssertSchemaReferences(JsonElement schema, string schemaName)
    {
        Assert.True(schema.TryGetProperty("$ref", out var reference), $"Schema should reference {schemaName}.");
        Assert.EndsWith($"/{schemaName}", reference.GetString());
    }

    private static void AssertOperationDocumented(JsonElement operation, string operationId, string summary)
    {
        Assert.Equal(operationId, operation.GetProperty("operationId").GetString());
        Assert.Equal(summary, operation.GetProperty("summary").GetString());
        Assert.False(string.IsNullOrWhiteSpace(operation.GetProperty("description").GetString()));
        Assert.True(operation
            .GetProperty("responses")
            .GetProperty("200")
            .GetProperty("content")
            .GetProperty("application/json")
            .TryGetProperty("example", out _));
    }

    private static void AssertCalculationOperation(JsonElement operation, string requestSchemaName, string responseSchemaName, string expectedResponseExampleProperty)
    {
        var requestMediaType = operation
            .GetProperty("requestBody")
            .GetProperty("content")
            .GetProperty("application/json");
        AssertSchemaReferences(requestMediaType.GetProperty("schema"), requestSchemaName);
        Assert.True(requestMediaType.TryGetProperty("example", out _));

        var responseMediaType = operation
            .GetProperty("responses")
            .GetProperty("200")
            .GetProperty("content")
            .GetProperty("application/json");
        AssertSchemaReferences(responseMediaType.GetProperty("schema"), responseSchemaName);
        Assert.True(responseMediaType.GetProperty("example").TryGetProperty(expectedResponseExampleProperty, out _));

        var badRequestMediaType = operation
            .GetProperty("responses")
            .GetProperty("400")
            .GetProperty("content")
            .GetProperty("application/json");
        Assert.Equal(2, badRequestMediaType.GetProperty("schema").GetProperty("oneOf").GetArrayLength());
        Assert.True(badRequestMediaType.TryGetProperty("example", out _));
    }
}
