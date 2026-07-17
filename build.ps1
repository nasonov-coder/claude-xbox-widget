# Builds a self-contained single-file ClaudeGameAssist.exe into dist/
param([string]$Runtime = "win-x64")

dotnet publish "$PSScriptRoot/src/ClaudeGameAssist/ClaudeGameAssist.csproj" `
    -c Release -r $Runtime --self-contained `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -o "$PSScriptRoot/dist"

Write-Host ""
Write-Host "Done -> $PSScriptRoot\dist\ClaudeGameAssist.exe"
