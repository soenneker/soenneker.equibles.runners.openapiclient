[![](https://img.shields.io/github/actions/workflow/status/soenneker/Soenneker.Equibles.Runners.OpenApiClient/build-and-test.yml?style=for-the-badge)](https://github.com/soenneker/Soenneker.Equibles.Runners.OpenApiClient/actions/workflows/build-and-test.yml)
[![](https://img.shields.io/github/actions/workflow/status/soenneker/Soenneker.Equibles.Runners.OpenApiClient/daily-automatic-update.yml?style=for-the-badge&label=Daily%20Update)](https://github.com/soenneker/Soenneker.Equibles.Runners.OpenApiClient/actions/workflows/daily-automatic-update.yml)

# ![](https://user-images.githubusercontent.com/4441470/224455560-91ed3ee7-f510-4041-a8d2-3fc093025112.png) Soenneker.Equibles.Runners.OpenApiClient
### Regenerates Soenneker.Equibles.OpenApiClient from the Equibles OpenAPI document.

## Local preview

With Kiota installed, run the following from the repository root in PowerShell. Use a new or empty directory. Preview mode skips cloning, committing and pushing.

```powershell
$env:ASPNETCORE_ENVIRONMENT = "Local"
dotnet run --no-launch-profile --project src/Soenneker.Equibles.Runners.OpenApiClient -- --Equibles:OutputDirectory=./preview
```

The runner downloads [the current specification](https://api.equibles.com/openapi/v1.json), combines the two market-status response shapes for Kiota, and generates C# under `src` in the output directory. Set `Equibles:ClientGenerationUrl` to override the source. Without an output directory, the scheduled workflow builds and pushes updates to the client repository.
