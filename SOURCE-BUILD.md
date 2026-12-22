# ServiceCenter 0.32.3 source and build inputs

The optional speech archive is verified against the exact published ZIP, including its size and SHA-256 in ComponentFiles.cs. For a new release, run Publish-SpeechSender.ps1 before building the main program and pin the resulting artifact, version and URL there. Do not repackage it after building. Update313Checks uses simulated downloads by default. Its optional --live mode accepts the ZIP and the 16 kHz mono speech fixture, and reads the local Ollama inventory.

The source archive preserves the relative `src/ServiceCenter`, `src/Unigram`,
`src/Win2D` and `src/wallet-engine` layout. Unigram's submodules and the applied
TDLib patch are included. No account credentials or user data are needed to
compile. Normal use requires your own Telegram API ID/hash and account login.

## Pinned sources

- Unigram: https://github.com/TelegramMessenger/Unigram at
  `a82e016fade080651e0c12ba1afd98fb5f727ac3`, GPL-3.0-only.
  Submodule revisions: `source-pins/unigram-submodule-pins.txt` in the archive.
- TDLib: `e7ac61dd69409c31b3c8c7367b33b07eecce701f`, with Unigram's
  `Libraries/tdjson/tdjson.patch` already applied in this source tree.
- Win2D 1.4.0 MIT source: https://github.com/microsoft/Win2D at
  `25680382dd2136779e10ea6084f0c5ba437ae288`. Local vcxproj changes adapt desktop
  tool defaults; the package's Microsoft-signed native binary is not shipped.
- Wallet engine: https://github.com/i582/wallet-engine at
  `e59e0d89d7ee90c388bf36e3334c5b276f396697`; Cargo.lock retained.
- tlottie 1.0.6: https://github.com/dkaraush/tlottie at `92df98d`, MIT.
  This pinned source is included under `src/tlottie`; its build instructions
  are in `src/Unigram/Libraries/tlottie/README.md`. Rebuild the no_std static
  library and copy it to `src/Unigram/Libraries/tlottie/lib/x64/tlottie.lib`
  before building the native components. The released application uses
  upstream's unmodified prebuilt library from this revision.
- vcpkg: https://github.com/microsoft/vcpkg at
  `ed403b337098c6dab8fbdf4dfdba9ec89612eb27`. Fetch its full history into
  `src/vcpkg` and bootstrap. The Unigram manifest pins its dependency baseline
  `c3867e714dd3a51c272826eea77267876517ed99` and custom ports with download hashes.
- The WebRTC port consumes the unchanged UnigramDev/deps release
  `webrtc-2026-11-25-1`. Exact URLs and SHA-512 values are in
  `Libraries/vcpkg-ports/webrtc/portfile.cmake`. Its source/build projects are
  https://github.com/UnigramDev/webrtc-uwp and https://github.com/UnigramDev/deps.
  The source archive is not an offline mirror of all downloaded third-party
  build inputs. Keep the port and pinned checksums when rebuilding.
- LibreOffice's version, source distribution and license are described in
  `installer/converter-SOURCE.txt`. The unmodified converter is prepared under
  `tools/libreoffice`; it is not part of this application's source tree.
- NuGet versions are pinned in project files; Rust dependencies in Cargo.lock;
  vcpkg recipes preserve source URLs/hashes. Licenses are in the application
  and dependency source trees and the binary payload's `licenses` folders.

## Environment used

Windows 11 x64; PowerShell 7; Git; .NET SDK 10.0.403 (`tools/dotnet`) and
11.0.100 (`tools/dotnet11`); VS 2026 Build Tools v145/Clang for Unigram;
VS 2022 v143 14.44.35207 for Win2D; Windows SDK 10.0.26100.0;
CMake 4.4.0 (`tools/cmake/cmake-4.4.0-windows-x86_64/bin`), PHP 8.4.13
(`tools/php`), Rust 1.96.1/rustup/cargo on PATH; Inno Setup under `tools/inno`.
Use the normal Windows desktop with permission to start local child windows.

Set DOTNET_CLI_HOME to `tools/cli-home`, NUGET_PACKAGES to `tools/packages/`
(trailing separator required), DOTNET_CLI_TELEMETRY_OPTOUT=1. Create
`artifacts/music-nuget.config` with nuget.org as a package source. Build scripts
set the remaining environment variables. Downloads are required on first build.

## Build order

1. Initialize pinned sources/submodules or extract the included source tree.
   The omitted test262 suites are not required to build the application.
2. From `src/Unigram/Libraries/tdjson`, run `build.ps1 -vcpkg_root
   <absolute path>/src/vcpkg -arch x64 -target windows`. Add CMake/PHP to PATH.
3. In `src/wallet-engine`, run `cargo build --release --locked --target
   x86_64-pc-windows-msvc`. Copy the release wallet_engine.dll to
   `src/Unigram/Libraries/wallet-engine/x64`. Widgets' native project builds
   Nova from its included Rust source and lockfile automatically.
4. Run `Build-Win2DSource.ps1 -Restore`.
5. If WinUI's CLI resource-name issue #11157 affects the build language, build
   `tools/WinUICompilerFix` and run it as described in its Program.cs. It creates
   a separate compiler copy under `tools/unigram-xaml-compiler`; diagnostics are
   not disabled. This tool is not distributed in the installed application.
6. Run `Build-UnigramDev.ps1 -Native -Restore -Configuration Release`, then
   `Publish-Unigram.ps1`. This uses regular managed .NET, not NativeAOT.
7. Prepare the unmodified LibreOffice converter, then run `build.ps1`.
   The development build runs 36 check suites. Public source omits historical
   test fixtures with local media references. The script runs the included suites.
   Use `./build.ps1 -PackageOnly` to skip the development suites. Both modes
   check the output process and native payload.
8. Compile the separate installer test with `tools/inno/ISCC.exe /DTestBuild
   installer/ServiceCenter.iss` and run `tests/installer-stage3.ps1 -Version 0.32.3 -BaselineSetup artifacts/ServiceCenter-Test-Setup-0.32.2.exe`.
9. `Package-Source.ps1` packages the accompanying application source. No
   generated binaries, live profiles, credentials or user presentation files
   are included in that archive.

Build results are not claimed to be bit-for-bit reproducible. Live Telegram
authorization, actual sending and Windows 10 require user-environment validation.

## Release 0.32.3 layout

The application payload is built under artifacts/release-0.32.3/app. This version requires the matching Telegram client under artifacts/Unigram-0.32.3 for opening the pinned bot by verified ID and running concurrent assignments. Publish-Unigram.ps1 prepares that component. The build script copies it into the new payload, prepares notices and passes version and payload arguments to Inno Setup. Run tests/source-release-check.ps1 -Version 0.32.3 on the resulting source archive.

Update311Checks starts two isolated local windows and exercises pairing, reconnect, simulated model requests and live caption transport. Publish-SpeechSender.ps1 builds the optional speech ZIP separately. Use Prepare-SpeechAssets.ps1 for the pinned model and speech test sample.

Update31Checks exercises first-run, migration, disconnected screens, language changes and reopening setup from settings with isolated profiles. Set SERVICECENTER_TEST_VIEWS to an empty local folder to capture the wizard in the test harness. To test an actual first launch, use a new empty SERVICECENTER_DATA directory.

The update helper uses .NET 10 and is built as a self-contained executable.
The official signing key is not required for compilation or local installation.
Forks distributing updates must configure their own repository, key pair and
release notes in src/ServiceCenter/Updates/ReleaseIdentity.cs. Sign-Release.ps1
uses a local Windows key to sign the metadata for the installer. Its generated
notes include the machine-readable marker required by the client. Test the
feed with `dotnet run --project tests/Update301Checks -c Release -- --live`.
Add `--download` to verify the installer without launching it.

## Assistant tests in 0.30.0

Update30Checks uses temporary Windows profiles, an offline Telegram substitute, a local TLS connection and a simulated model by default. The optional command `dotnet run --project tests/Update30Checks -c Release -- --live` expects Qwen3.5 4B in a local Ollama instance on 127.0.0.1 port 11439. Use `--live-web` separately to test two public Wikipedia lookups.

For the optional native fixture, build Unigram using `Build-UnigramDev.ps1 -Native -Restore -Configuration Debug`. Run `dotnet run --project tests/UnigramEndToEndChecks -c Debug -- src/Unigram/Telegram/bin/winui/x64/Debug/net11.0-windows10.0.26100.1/win-x64/Telegram.exe path/to/sample.pptx --assistant --hidden`. Use a sample PPTX containing the song Я переможу. Both components require Debug configuration for mock mode. The fixture creates its own profile.

The installer retention check covers a synthetic protected journal, the model choice, service plans, materials, cache preferences, named queues and music bindings.

## Local model tests in 0.29.0

Update29Checks uses a loopback-only HTTP stub and an isolated WPF profile by
default. It tests model selection, preservation of prior choices, remote tag
rejection, scoring, cancellation, image separation and the service guard.
The speech sender remains at 0.10.0. Ollama and its weights are external
runtime options and are excluded from the setup and source packages.

For optional live trials, start a separate local Ollama server on
127.0.0.1:11439 with cloud disabled and both qwen3.5:9b and qwen3.5:4b
already downloaded. Run Prepare-SpeechAssets.ps1 first. From the source root,
run each command separately with the local SDK on PATH.

```powershell
dotnet run --project tests/Update29Checks -c Release -- --live qwen3.5:9b
dotnet run --project tests/Update29Checks -c Release -- --live qwen3.5:4b
dotnet run --project tests/Update29Checks -c Release -- --live-ui
```

The first two commands run one model with and without CPU Whisper. Optionally
append paths of local test PPTX files you have permission to use. Each test
reads one slide, inserts a typo in memory, measures exact recovery and checks
the source hash. The transcript, microphone and operator profile are never
used as model input. The last command runs the settings comparison using both
installed models. Set SERVICECENTER_TEST_VIEWS to a directory for captures.

## Service protection in 0.28.0

Update28Checks uses isolated operator profiles, a generated multi-slide
presentation, simulated audio and model probes, a test monitor and an
independent output pipe. It exercises the five-second standby transition,
projector removal and return, service start and end, close confirmation,
state checkpoints, recovery choices and silent startup. Use
SERVICECENTER_TEST_VIEWS to capture the preflight and recovery windows.
The upgrade check uses the 0.27.0 test installer and a populated service plan.
The Unigram native payload and its shared protocol remain unchanged.

## Service plans in 0.27.0

Update27Checks boots two isolated profiles and pairs them over loopback TLS.
It tests the queue tabs, event templates, ordering, operator notes, preview
while another slide is live, saved progress, paired PPTX versions, music
exclusion, two-way delivery and restart. The test does not use a real display.
Set SERVICECENTER_TEST_VIEWS to a folder to capture the plan and its dialogs.
Both peers must negotiate materials/2 for plan transfer. For ordinary file
transfer the connection can still use materials/1 with older clients.
Use the 0.26.0 test installer as the baseline. The native Unigram component
and its bridge are unchanged.

## Library review in 0.26.0

Update26Checks creates a temporary library of 2,101 PPTX files, then verifies
the review screen, comparison window, primary version, missing accompaniments,
and trash restoration in an isolated WPF profile. It also tests cancellation
and rejection of stale results. SERVICECENTER_EXAMPLE_DIR enables optional
checks on copies of the same three PowerPoint samples used by Update24Checks.
The native client and Telegram protocol are unchanged from 0.25.0.
The library database now includes the preferred table. The optional review cache
is created only when an operator starts the library review.

## Comparison and transfers in 0.25.0

Update25Checks exercises whole-song text alignment, slide repair and undo, plus
two isolated WPF profiles that transfer sample materials over a loopback TLS
connection. The Unigram sources and shared Telegram protocol remain unchanged
from 0.24.0. The session code for the two computers is ephemeral.
For the optional compatibility check, set SERVICECENTER_OLD_HOST to the full
path of a trusted ServiceCenter.dll from the 0.24.0 release on the build PC.
SERVICECENTER_EXAMPLE_DIR also enables the optional check of the sample song
in two distinct layouts as described below.

## Song creation and conversion in 0.24.0

Rebuild and publish the client with Publish-Unigram.ps1 before build.ps1.
The Telegram attachment menu and the shared message format changed in this release.
Update24Checks creates temporary PPTX files, validates them with the Open XML SDK
and runs the presenter and conversion workflow in a separate profile.
Optional tests use SERVICECENTER_EXAMPLE_DIR with the two example files named
by Update23Checks. Place Я переможу.pptx in the parent of this directory.
These private examples are excluded from the source archive.

## Projection profiles in 0.23.0

Update23Checks verifies slide rendering, profile migration and the output
connection with a test surface. It uses the same eight-slide presentation as
Update21Checks. Optionally set SERVICECENTER_EXAMPLE_DIR to the folder with
the legacy PPT and chroma PPTX examples named in Update23Checks/Program.cs.
The checks work on temporary copies. Profile data belongs to the local state
and is excluded from the release payload. The Unigram build and bridge
protocol from 0.22.0 are unchanged.

## Music sources in 0.22.0

The music player uses Windows Media Foundation through NAudio for local video
soundtracks. Update22Checks reads soundtrack.mp4, a three-second QVGA clip with a synthetic 440 Hz AAC track generated by Windows MediaComposition, and
uses a test audio output. Its default run is offline. Set
SERVICECENTER_CHECK_EMBED=1 for an additional muted YouTube check using
WebView2. The playlist and queue checks use the same eight-slide fixture as
Update21Checks. Run Publish-Unigram.ps1 again for the new music commands.

## Materials and Telegram in 0.21.0

Rebuild the managed Unigram client with Publish-Unigram.ps1 for the new material
selection event and the shareMaterial command. Include the linked protocol sources,
Telegram/Services/ServiceCenterSelection.WinUI.cs and ServiceCenterIntegration.WinUI.cs.
Update21Checks uses a local copy of the eight-slide fixture described below and
creates temporary examples for the other media types. Its Telegram input is simulated.
The bridge and command tests exercise the local transports without contacting recipients.

## Presentation preparation in 0.20.0

The bundled Python/UNO bridge also exports PDF from a private Impress instance.
Its version-specific profile under %TEMP%/ServiceCenter-Impress is reused across
starts. Concurrent instances acquire separate slots. Per-user presentation-cache
entries contain a PDF when needed and indexed PNG frames for preview and output.
Update20Checks uses the eight-slide Я переможу.pptx fixture with notes on slide 7
(SERVICECENTER_SAMPLE can point to a local copy). It exercises priority ordering,
age and size limits, file replacements, recovery and cache preferences.
Set SERVICECENTER_TEST_VIEWS to save previews of the queue and cache settings.

## Speaker notes in 0.19.0

PowerPointNotes.cs reads the PPTX relationship graph and edits notes on a staged copy.
The application embeds Notes/LegacyNotes.py. It runs with the Python and UNO runtime
in the converter's program directory and connects to the private LibreOffice renderer.
Include python.exe, its bundled runtime, pyuno.pyd and uno.py in the converter.
Update19Checks uses the local sample Я переможу.pptx and, when present, the old
binary-format PPT sample. Edits and backups are made in an isolated test folder.
Set SERVICECENTER_TEST_VIEWS to save operator and editor previews.

## Speech module

Run Prepare-SpeechAssets.ps1 before the complete test suite; this obtains the pinned multilingual tiny model and public audio fixture with SHA-256 checks. Publish-SpeechSender.ps1 builds the separate self-contained CPU sender, includes its model/CRT/OpenMP and component notices, and verifies real inference from the published executable. The main build references only ServiceCenter.Speech, not the native model runtime. See docs/19-subtitles.md and installer/speech/SOURCE.txt for pinned revisions and limitations. System.Speech is used only for optional synthetic test input, never to capture or play user audio. Reference presentation/Bible regression tests still require the user-supplied local fixtures described in their projects; application publishing itself can use build.ps1 -PackageOnly without those private files.

## Operator window and embedded Telegram in 0.18.0

Rebuild the Unigram component to include the MainPage changes. Update18Checks
exercises real window bounds, restore, a second display when connected,
the Bible menu and compact notifications. Set SERVICECENTER_TEST_VIEWS
to a directory to save the test views. The Debug UnigramEndToEndChecks
option --header checks the native search and menu placement using UI Automation
in the isolated mock account. It can be combined with --assistant.

## Local assistant in 0.17.0

Rebuild the embedded client using Publish-Unigram.ps1. The linked command
protocol and ClientService changed. Use the 0.16.1 test installer for the
isolated upgrade check. Update17Checks includes offline model and messaging
fixtures. Setting SERVICECENTER_LOCAL_MODEL_TEST=1 adds a synthetic request
to a local Ollama test instance at 127.0.0.1 port 51434 with qwen3:1.7b.
The debug UnigramEndToEndChecks option --assistant uses the dedicated mock
account. Neither Ollama nor any generative weights are bundled in this release.

## Settings in 0.16.1

Use the 0.16.0 test installer for the isolated upgrade. Update16Checks verifies
the settings and comparison windows together. A paired host starts with an
empty selection. Ending comparison clears the shared set. Closing access in
settings revokes the session. The Unigram payload remains unchanged.

## Operator tools in 0.16.0

Update16Checks runs two isolated operator windows with a loopback TLS connection.
It uses copies of the eight-slide reference deck, selected via SERVICECENTER_TEST_PPTX
or the default location in the test. The optional legacy PPT test uses the existing
stage4 fixture. The Open XML SDK is a test dependency only. The application uses
System.IO.Packaging from the desktop runtime. Compare the Unigram sources using
tests/source-release-check.ps1 -NativeBaseline -Archive artifacts/ServiceCenter-Source-0.15.0.zip.
For the isolated upgrade check pass -BaselineSetup with the 0.15.0 test installer.
A separate physical LAN test is needed to exercise the actual network adapters
and local firewall configuration.

## Operator tools in 0.15.0

Rebuild the Unigram component with Publish-Unigram.ps1. UnigramBridgeChecks
exercises both video packet types over the named pipe. Update15Checks uses
a dedicated state directory, a simulated output and synthetic four-second
silent SMPTE color bars. The fixtures use 320×180 at 12 fps, H.264 and VP9.
To recreate them, use the FFmpeg lavfi input smptebars=size=320x180:rate=12
with -t 4 -an -pix_fmt yuv420p -g 12 and libx264 or libvpx-vp9.
The normal test is offline. Passing --youtube to Update15Checks additionally
opens the official YouTube demo in the embedded player without starting it.
WebView2 Runtime and Windows media support are required to exercise both paths.
Use the 0.14.0 test setup as the baseline for the 0.15.0 installer check.
The production installer GUID is also the identifier for the embedded player.

## Operator tools in 0.14.0

Build the matching Unigram and WPF payloads. Run UnigramBridgeChecks for the
new attachment command and Update14Checks for the cache, slide comparisons,
operator choices and music bindings. The latter uses an isolated copy of the
existing eight-slide test presentation. For the optional offline UI probe,
set SERVICECENTER_TEST_NOTICE_CHAT=1 and use UnigramHostChecks with
--unigram-fixture and a Debug build of Telegram.exe. The probe generates
a placeholder attachment and logs the requested action without invoking
PowerPoint. To test an installed PowerPoint separately, pass --powerpoint
to Update14Checks. This optional mode opens a generated presentation with the
same host command and Internet origin marking used for Telegram attachments.
Close the generated document after inspection. The release installer test uses the test setup of 0.13.0 as its
baseline. See docs/23-update-0140.md.

## Operator tools in 0.13.0

The embedded chat uses the new notification bridge shared with the host. Use matching
0.13.0 components. Run UnigramBridgeChecks and Update13Checks to cover transport,
notification lifetime, focus retention, the Bible footer, column persistence and
the compact search popup. Set SERVICECENTER_TEST_VIEWS to an output directory for
optional render samples. Run the isolated installer check with the test setup
of 0.12.0 as the baseline. See docs/22-update-0130.md.

## Operator tools in 0.12.0

The browser workspace and operator GIF viewer were removed at the user's request. WebView2 remains a dependency of legacy Telegram media viewing. Update12Checks covers panel resizing/restore strips, title commands, one-line Bible wheel behavior, scoped Telegram search and imports, renderer performance and parent-death cleanup. The separately delivered speech sender 0.10.0 remains compatible. See docs/21-update-0120.md.
