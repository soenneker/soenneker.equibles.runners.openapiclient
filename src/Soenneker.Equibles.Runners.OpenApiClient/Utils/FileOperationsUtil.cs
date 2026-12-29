using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using Soenneker.Extensions.String;
using Soenneker.Git.Util.Abstract;
using Soenneker.Equibles.Runners.OpenApiClient.Utils.Abstract;
using Soenneker.Utils.Dotnet.Abstract;
using Soenneker.Utils.Environment;
using System;
using System.IO;
using System.Text.Json.Nodes;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Soenneker.Extensions.ValueTask;
using Soenneker.Kiota.Util.Abstract;
using Soenneker.OpenApi.Fixer.Abstract;
using Soenneker.Utils.Directory.Abstract;
using Soenneker.Utils.File.Abstract;
using Soenneker.Utils.File.Download.Abstract;
using Soenneker.Utils.Yaml.Abstract;
using System.Collections.Generic;

namespace Soenneker.Equibles.Runners.OpenApiClient.Utils;

public sealed class FileOperationsUtil : IFileOperationsUtil
{
    private readonly ILogger<FileOperationsUtil> _logger;
    private readonly IConfiguration _configuration;
    private readonly IGitUtil _gitUtil;
    private readonly IDotnetUtil _dotnetUtil;
    private readonly IKiotaUtil _kiotaUtil;
    private readonly IOpenApiFixer _openApiFixer;
    private readonly IFileDownloadUtil _fileDownloadUtil;
    private readonly IFileUtil _fileUtil;
    private readonly IDirectoryUtil _directoryUtil;
    private readonly IYamlUtil _yamlUtil;

    public FileOperationsUtil(ILogger<FileOperationsUtil> logger, IConfiguration configuration, IGitUtil gitUtil, IDotnetUtil dotnetUtil,
        IFileDownloadUtil fileDownloadUtil, IFileUtil fileUtil, IDirectoryUtil directoryUtil, IKiotaUtil kiotaUtil, IOpenApiFixer openApiFixer,
        IYamlUtil yamlUtil)
    {
        _logger = logger;
        _configuration = configuration;
        _gitUtil = gitUtil;
        _dotnetUtil = dotnetUtil;
        _kiotaUtil = kiotaUtil;
        _openApiFixer = openApiFixer;
        _fileDownloadUtil = fileDownloadUtil;
        _fileUtil = fileUtil;
        _directoryUtil = directoryUtil;
        _yamlUtil = yamlUtil;
    }

    public async ValueTask Process(CancellationToken cancellationToken = default)
    {
        string? output = _configuration["Equibles:OutputDirectory"];
        if (output != null)
        {
            if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
                throw new InvalidOperationException("Choose an empty Equibles output directory.");

            Directory.CreateDirectory(output);
        }

        string gitDirectory = output ?? await _gitUtil.CloneToTempDirectory($"https://github.com/soenneker/{Constants.Library.ToLowerInvariantFast()}", cancellationToken: cancellationToken);

        string targetFilePath = Path.Combine(gitDirectory, "openapi.json");

        await _fileUtil.DeleteIfExists(targetFilePath, cancellationToken: cancellationToken);

        string openApiDocumentUrl = _configuration["Equibles:ClientGenerationUrl"] ?? "https://api.equibles.com/openapi/v1.json";

        string? filePath = await _fileDownloadUtil.Download(openApiDocumentUrl,
            targetFilePath, fileExtension: ".json", cancellationToken: cancellationToken);

        if (filePath == null)
            throw new InvalidOperationException("Equibles OpenAPI document download failed.");

        if (!await StartsWithJsonContainer(filePath, cancellationToken))
        {
            string convertedFilePath = Path.Combine(gitDirectory, "openapi.converted.json");
            await _fileUtil.DeleteIfExists(convertedFilePath, cancellationToken: cancellationToken);
            await _yamlUtil.SaveAsJson(filePath, convertedFilePath, cancellationToken: cancellationToken);
            filePath = convertedFilePath;
        }

        string fixedFilePath = Path.Combine(gitDirectory, "openapi.fixed.json");
        await _fileUtil.DeleteIfExists(fixedFilePath, cancellationToken: cancellationToken);
        string normalizedPath = Path.Combine(gitDirectory, "openapi.normalized.json");
        JsonNode document = JsonNode.Parse(await File.ReadAllTextAsync(filePath, cancellationToken))
            ?? throw new InvalidDataException("Expected an Equibles OpenAPI document.");
        NormalizeMarketStatus(document);
        await File.WriteAllTextAsync(normalizedPath, document.ToJsonString(), cancellationToken);
        try
        {
            await _openApiFixer.Fix(normalizedPath, fixedFilePath, cancellationToken).NoSync();
        }
        finally
        {
            File.Delete(normalizedPath);
        }

        if (output is null)
            await _kiotaUtil.EnsureInstalled(cancellationToken);

        string srcDirectory = Path.Combine(gitDirectory, "src", Constants.Library);

        if (output is null)
            await DeleteAllExceptCsproj(srcDirectory, cancellationToken);

        await _kiotaUtil.Generate(fixedFilePath, "EquiblesOpenApiClient", Constants.Library, gitDirectory, cancellationToken).NoSync();

        if (output is null)
            await BuildAndPush(gitDirectory, cancellationToken).NoSync();
    }

    // Equibles returns either a US session or a list envelope without a discriminator.
    internal static void NormalizeMarketStatus(JsonNode document)
    {
        JsonNode? response = document["paths"]?["/v1/market/status"]?["get"]?["responses"]?["200"]?["content"]?["application/json"];
        if (response?["schema"]?["oneOf"] is not JsonArray variants)
            return;

        JsonObject schemas = document["components"]!["schemas"]!.AsObject();
        var properties = new JsonObject();
        foreach (JsonNode? variant in variants)
        {
            string name = variant!["$ref"]!.GetValue<string>().Split('/')[^1];
            foreach (var property in schemas[name]!["properties"]!.AsObject())
                properties.Add(property.Key, property.Value?.DeepClone());
        }

        schemas["MarketStatusResponse"] = new JsonObject { ["type"] = "object", ["properties"] = properties };
        response["schema"] = new JsonObject { ["$ref"] = "#/components/schemas/MarketStatusResponse" };
    }

    private async ValueTask DeleteAllExceptCsproj(string directoryPath, CancellationToken cancellationToken = default)
    {
        if (!(await _directoryUtil.Exists(directoryPath, cancellationToken)))
        {
            _logger.LogWarning("Directory does not exist: {DirectoryPath}", directoryPath);
            return;
        }

        try
        {
            // Delete all files except .csproj
            List<string> files = await _directoryUtil.GetFilesByExtension(directoryPath, "", true, cancellationToken);
            foreach (string file in files)
            {
                if (!file.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        await _fileUtil.Delete(file, ignoreMissing: true, log: false, cancellationToken);
                        if (_logger.IsEnabled(LogLevel.Information))
                            _logger.LogInformation("Deleted file: {FilePath}", file);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Failed to delete file: {FilePath}", file);
                    }
                }
            }

            // Delete all empty subdirectories
            List<string> dirs = await _directoryUtil.GetAllDirectoriesRecursively(directoryPath, cancellationToken);
            // Process children before parents without allocating LINQ sorting buffers.
            dirs.Sort(static (left, right) => right.Length.CompareTo(left.Length));
            foreach (string dir in dirs)
            {
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!System.IO.Directory.EnumerateFileSystemEntries(dir).Any())
                    {
                        await _directoryUtil.Delete(dir, cancellationToken);
                        if (_logger.IsEnabled(LogLevel.Information))
                            _logger.LogInformation("Deleted empty directory: {DirectoryPath}", dir);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to delete directory: {DirectoryPath}", dir);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "An error occurred while cleaning the directory: {DirectoryPath}", directoryPath);
        }
    }

    private async ValueTask<bool> StartsWithJsonContainer(string path, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(_fileUtil.OpenRead(path, log: false));
        var buffer = new char[128];
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), cancellationToken)) != 0)
        {
            ReadOnlySpan<char> text = buffer.AsSpan(0, count).TrimStart();
            if (!text.IsEmpty)
                return text[0] is '{' or '[';
        }

        return false;
    }

    private async ValueTask BuildAndPush(string gitDirectory, CancellationToken cancellationToken)
    {
        string projFilePath = Path.Combine(gitDirectory, "src", Constants.Library, $"{Constants.Library}.csproj");

        await _dotnetUtil.Restore(projFilePath, cancellationToken: cancellationToken);

        bool successful = await _dotnetUtil.Build(projFilePath, true, "Release", false, cancellationToken: cancellationToken);

        if (!successful)
            throw new InvalidOperationException("The generated Equibles client failed to build.");

        string gitHubToken = EnvironmentUtil.GetVariableStrict("GH__TOKEN");
        string name = EnvironmentUtil.GetVariableStrict("GIT__NAME");
        string email = EnvironmentUtil.GetVariableStrict("GIT__EMAIL");

        await _gitUtil.CommitAndPush(gitDirectory, "Automated update", gitHubToken, name, email, cancellationToken);
    }
}
