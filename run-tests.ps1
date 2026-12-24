$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root "tests\Launcher.Tests\Launcher.Tests.csproj"
$exe = Join-Path $root "tests\Launcher.Tests\bin\Debug\net11.0-windows\Launcher.Tests.exe"

dotnet build $project -c Debug --nologo
if ($LASTEXITCODE -ne 0) {
    throw "Test build failed with exit code $LASTEXITCODE"
}

& $exe
exit $LASTEXITCODE
