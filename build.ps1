<#
.SYNOPSIS
  Builds Pouch.exe with nothing but Windows and PowerShell 7. No SDK, no package, no download.
.EXAMPLE
  pwsh -File build.ps1          # builds Pouch.exe
.EXAMPLE
  pwsh -File build.ps1 -Test    # builds and runs the tests
.NOTES
  The same sources give the same bytes, in any folder and on any computer whose PowerShell brings the same compiler. The last line says which one it was.
#>
param([switch]$Test, [string]$Out, [string]$Only = '')
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
function Stop-Build($why) { "BUILD FAILED: $why"; exit 1 }

if ($PSVersionTable.PSVersion.Major -lt 7) { Stop-Build 'this needs PowerShell 7, not Windows PowerShell: run pwsh -File build.ps1.' }
if (-not $IsWindows) { Stop-Build 'Pouch can only be built on Windows.' }
$fx = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"; $winmd = "$env:WINDIR\System32\WinMetadata"
$refs = @('mscorlib', 'System', 'System.Core', 'System.Drawing', 'System.Xaml', 'System.Runtime', 'System.Runtime.WindowsRuntime', 'System.Runtime.InteropServices.WindowsRuntime', 'WPF\WindowsBase', 'WPF\PresentationCore', 'WPF\PresentationFramework', 'WPF\UIAutomationTypes', 'WPF\UIAutomationProvider' | ForEach-Object { "$fx\$_.dll" })
# What Windows says about its own engines for text and PDF files.
$refs += 'Foundation', 'Data', 'Graphics', 'Media', 'Storage', 'Globalization', 'UI' | ForEach-Object { "$winmd\Windows.$_.winmd" }
foreach ($f in "$PSHOME\Microsoft.CodeAnalysis.dll", "$PSHOME\Microsoft.CodeAnalysis.CSharp.dll") { if (-not (Test-Path -LiteralPath $f)) { Stop-Build "this PowerShell comes without its C# compiler ($f is missing): install PowerShell 7 from Microsoft." } }
foreach ($f in $refs) { if (-not (Test-Path -LiteralPath $f)) { Stop-Build "$f is missing: .NET Framework 4.8 and the WinMetadata folder come with Windows 11 and Windows Server 2025 with a desktop." } }

Add-Type -Path "$PSHOME\Microsoft.CodeAnalysis.dll"
Add-Type -Path "$PSHOME\Microsoft.CodeAnalysis.CSharp.dll"
$ns = 'Microsoft.CodeAnalysis'

# In the same order everywhere, under names that do not say where the folder is, and with the same line endings however git wrote them.
function Get-Sources($folder, $kind) { $n = [string[]]@(Get-ChildItem -LiteralPath "$PSScriptRoot\$folder" -Filter "*.$kind" | ForEach-Object Name); [Array]::Sort($n, [StringComparer]::Ordinal); $n | ForEach-Object { "$folder/$_" } }
function Read-Source($name) { [IO.File]::ReadAllText("$PSScriptRoot\$name").Replace("`r`n", "`n") }
$sources = @(Get-Sources src cs); if ($Test) { $sources += @(Get-Sources tests cs) }
if (-not $Out) { $Out = if ($Test) { Join-Path ([IO.Path]::GetTempPath()) 'pouch-tests\PouchTests.exe' } else { "$PSScriptRoot\Pouch.exe" } }
[void](New-Item -ItemType Directory -Force (Split-Path $Out))

# The XAML files travel inside the program as they are: written in the code, each letter would take twice the room.
$xaml = @(Get-Sources src xaml)
$embedded = 'namespace Pouch { static class Embedded { static string Read(string name) { using (var r = new System.IO.StreamReader(typeof(Embedded).Assembly.GetManifestResourceStream(name))) return r.ReadToEnd(); }'
$embedded += -join ($xaml | ForEach-Object { $n = [IO.Path]::GetFileNameWithoutExtension($_); "`npublic static string $n => Read(`"$n`");" })
$embedded += "`n} }`nnamespace System.Runtime.CompilerServices { static class IsExternalInit { } }"

$symbols = [string[]]@(if ($Test) { 'TEST' })
$parse = ("$ns.CSharp.CSharpParseOptions" -as [type])::new([Microsoft.CodeAnalysis.CSharp.LanguageVersion]::CSharp12, [Microsoft.CodeAnalysis.DocumentationMode]::None, [Microsoft.CodeAnalysis.SourceCodeKind]::Regular, $symbols)
$trees = [Collections.Generic.List[Microsoft.CodeAnalysis.SyntaxTree]]::new()
foreach ($f in $sources) { $trees.Add([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText((Read-Source $f), $parse, $f, [Text.Encoding]::UTF8, [Threading.CancellationToken]::None)) }
$trees.Add([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($embedded, $parse, 'Embedded.cs', [Text.Encoding]::UTF8, [Threading.CancellationToken]::None))

$refs = [Microsoft.CodeAnalysis.MetadataReference[]]@($refs | ForEach-Object { [Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($_) })

$kind = if ($Test) { [Microsoft.CodeAnalysis.OutputKind]::ConsoleApplication } else { [Microsoft.CodeAnalysis.OutputKind]::WindowsApplication }
$options = [Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new($kind).WithPlatform([Microsoft.CodeAnalysis.Platform]::X64).WithOptimizationLevel([Microsoft.CodeAnalysis.OptimizationLevel]::Release).WithAllowUnsafe($false).WithDeterministic($true)
$compilation = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create([IO.Path]::GetFileNameWithoutExtension($Out), $trees, $refs, $options)

# The manifest says the version of Assembly.cs.
$version = $compilation.Assembly.Identity.Version
$manifest = [IO.MemoryStream]::new([Text.Encoding]::UTF8.GetBytes((Read-Source 'src/app.manifest').Replace('0.0.0.0', "$version")))
$icon = [IO.File]::OpenRead("$PSScriptRoot\assets\pouch.ico")
$resources = $compilation.CreateDefaultWin32Resources($true, $false, $manifest, $icon)
$exe = [IO.MemoryStream]::new()
$inside = [Microsoft.CodeAnalysis.ResourceDescription[]]@($xaml | ForEach-Object { $bytes = [Text.Encoding]::UTF8.GetBytes((Read-Source $_)); [Microsoft.CodeAnalysis.ResourceDescription]::new([IO.Path]::GetFileNameWithoutExtension($_), [Func[IO.Stream]] { [IO.MemoryStream]::new($bytes) }.GetNewClosure(), $false) })
# The lettering, for the many computers that lack our first choice. WPF looks for it in a resource file named after the program.
$letters = [IO.MemoryStream]::new(); $w = [Resources.ResourceWriter]::new($letters)
foreach ($n in Get-Sources assets/fonts ttf) { $w.AddResource("fonts/$([IO.Path]::GetFileName($n).ToLowerInvariant())", [IO.MemoryStream]::new([IO.File]::ReadAllBytes("$PSScriptRoot\$n")), $true) }
# Its licence goes wherever it goes.
$w.AddResource('fonts/ofl.txt', [IO.MemoryStream]::new([Text.Encoding]::UTF8.GetBytes((Read-Source 'assets/fonts/OFL.txt'))), $true)
$w.Generate(); $font = $letters.ToArray(); $w.Dispose()
$inside = [Microsoft.CodeAnalysis.ResourceDescription[]]($inside + [Microsoft.CodeAnalysis.ResourceDescription]::new("$($compilation.AssemblyName).g.resources", [Func[IO.Stream]] { [IO.MemoryStream]::new($font) }.GetNewClosure(), $true))
$result = $compilation.Emit($exe, $null, $null, $resources, $inside)
$icon.Dispose()

$bad = @($result.Diagnostics | Where-Object { $_.Severity -eq 'Error' })
if (-not $result.Success) { $bad | Select-Object -First 25 | ForEach-Object { $_.ToString() }; "BUILD FAILED: $($bad.Count) error(s)"; exit 1 }
@($result.Diagnostics | Where-Object { $_.Severity -eq 'Warning' -and $_.Id -notin 'CS0649', 'CS1701', 'CS1702' }) | Select-Object -First 15 | ForEach-Object { $_.ToString() }
[IO.File]::WriteAllBytes($Out, $exe.ToArray())
"Built $Out ($([math]::Round($exe.Length / 1KB)) KB)"
if (-not $Test) { "Version $($version.ToString(3)), SHA-256 $((Get-FileHash -LiteralPath $Out -Algorithm SHA256).Hash.ToLowerInvariant()), PowerShell $($PSVersionTable.PSVersion), compiler $([Diagnostics.FileVersionInfo]::GetVersionInfo("$PSHOME\Microsoft.CodeAnalysis.CSharp.dll").ProductVersion.Split("+")[0])" }
if ($Test) { & $Out @($Only -split '\|'); exit $LASTEXITCODE }
