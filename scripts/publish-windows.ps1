$ErrorActionPreference = "Stop"

$repositoryRoot = Resolve-Path (Join-Path $PSScriptRoot "..")
$projectPath = Join-Path $repositoryRoot "src\GestaoPro.Desktop\GestaoPro.Desktop.csproj"
$outputPath = Join-Path $repositoryRoot "artifacts\GestaoPro-win-x64"

dotnet publish $projectPath `
    --configuration Release `
    --runtime win-x64 `
    --self-contained true `
    -p:PublishSingleFile=false `
    --output $outputPath

if ($LASTEXITCODE -ne 0) {
    throw "A publicação do GestãoPro falhou com código $LASTEXITCODE."
}

Write-Host "Publicação criada em: $outputPath"
