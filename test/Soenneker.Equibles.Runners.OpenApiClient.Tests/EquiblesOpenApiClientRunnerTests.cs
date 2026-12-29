using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Soenneker.Equibles.Runners.OpenApiClient.Utils;
using Soenneker.Tests.HostedUnit;

namespace Soenneker.Equibles.Runners.OpenApiClient.Tests;

[ClassDataSource<Host>(Shared = SharedType.PerTestSession)]
public sealed class EquiblesOpenApiClientRunnerTests : HostedUnitTest
{
    public EquiblesOpenApiClientRunnerTests(Host host) : base(host)
    {
    }

    [Test]
    public async Task MergesMarketStatusFieldsOnce()
    {
        JsonNode document = JsonNode.Parse("""
            {
              "paths": {"/v1/market/status":{"get":{"responses":{"200":{"content":{"application/json":{
                "schema":{"oneOf":[{"$ref":"#/components/schemas/Single"},{"$ref":"#/components/schemas/List"}]}
              }}}}}}},
              "components":{"schemas":{
                "Single":{"properties":{"isOpen":{"type":"boolean"}}},
                "List":{"properties":{"data":{"type":"array"}}}
              }}
            }
            """)!;

        FileOperationsUtil.NormalizeMarketStatus(document);
        FileOperationsUtil.NormalizeMarketStatus(document);

        var properties = document["components"]!["schemas"]!["MarketStatusResponse"]!["properties"]!;
        await Assert.That(properties["isOpen"]!["type"]!.GetValue<string>()).IsEqualTo("boolean");
        await Assert.That(properties["data"]!["type"]!.GetValue<string>()).IsEqualTo("array");
        var response = document["paths"]!["/v1/market/status"]!["get"]!["responses"]!["200"]!["content"]!["application/json"]!;
        await Assert.That(response["schema"]!["$ref"]!.GetValue<string>()).IsEqualTo("#/components/schemas/MarketStatusResponse");
    }
}
