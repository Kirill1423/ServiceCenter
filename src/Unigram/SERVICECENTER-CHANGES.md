# ServiceCenter integration

## 0.30.0, 2026-12-17

The hosted client tracks up to five simultaneous operator tasks in separate
private chats. A typed history request returns up to 20 recent text messages
from a selected regular private contact on the active unlocked account.
The existing restrictions on self-destructing messages and the generic
TDLib query allowlist remain in place.

## 0.18.0, 2026-12-15

When hosted by ServiceCenter, MainPage places the account menu next to
the search field over an opaque theme surface and hides the duplicate
window caption. The standalone client retains the original title and drag
region. The debug fixture can check placement with --header.

## 0.17.0, 2026-12-15

ServiceCenterIntegration and ClientService track a single operator-delegated
private question for up to one hour. Search and delivery check the active,
unlocked account and exclude groups, bots and the account itself. The new
commands in CommandProtocol carry a chosen contact and a short question.
Follow-up operations use a task identifier. A fixed AI disclosure is allowed
once per task after an incoming message. Messages are collected in memory
from new updates after successful send. The generic TDLib query list is unchanged.
The desktop host maintains the pinned entry, assistant chat and model connection.

## 0.15.0, 2026-12-15

ChatView and ProfileTabPage offer video actions for selected messages.
ServiceCenterIntegration validates the active unlocked account, message,
permission to save, and attachment or YouTube ID before forwarding a selection.
ServiceCenterSelection uses a typed video command on the existing local pipe.
The host imports only the selected file or video ID. This action does not
send a message or start projection.

## 0.14.0, 2026-12-14

Added direct presentation actions in DocumentContent, SharedFileCell,
ChatView and ProfileTabPage. Clicking an eligible PPT, PPTX or PDF requests
a queue entry and a presenter preview. A separate context action requests
PowerPoint for PPT or PPTX. ServiceCenterIntegration checks the active account,
passcode, current attachment and save permission before sending the document
location over the existing process-checked pipe. It repeats the check if a
download was necessary. This explicit action does not expand the search scope
or grant the host a general Telegram messaging command.

## 0.13.0, 2026-12-14

The embedded WinUI window checks the native foreground root, visibility,
minimized state and keyboard focus. Pointer activation refreshes the visible
message slice and animation state. The operator palette covers the main page,
chat wallpaper, header and composer. The local wallpaper override leaves
the account's wallpaper unchanged. Embedded message notifications use a
process-checked local channel to the host, including removals. Native toast
history, toast creation and chat sounds are skipped for this integration.
An operator click requests navigation in the active unlocked account only.
The channel carries short notification text and an optional local avatar path.
It does not add a message sending command. See docs/22-update-0130.md.

0.12.0 additions, 2026-12-04–2026-12-05: embedded profiles always expose the shared
Files tab even with zero/unavailable counts; the chat menu has a direct Files
action and selects that tab on navigation. Embedded appearance uses the host's
dark/turquoise palette, shared control padding and corner radii. Shared metrics
are compiled into App.xaml; App.Resources is not mutated after initialization,
which avoids a WinUI fail-fast while resolving its self-based styles.
Changes apply locally without Telegram account-background requests. The Release
client is rebuilt from these sources; offline UI fixtures remain Debug-only.

Upstream: https://github.com/TelegramMessenger/Unigram
Base: a82e016fade080651e0c12ba1afd98fb5f727ac3 (2026-11-28).
Changes made 2026-12-01–2026-12-02. GPL-3.0-only; upstream notices retained.

- Explicit message context command «Найти песни из списка», available only in embedded mode for saveable text. Revalidates message and permissions before sharing original text/IDs with the host.
- Current-user named pipes, owner/child PID validation, bounded JSON and a narrow command allowlist. Read-only metadata/search/download commands share the existing TDLib session and receive loop. Search sources are selected groups/channels.
- Native original-file recipient picker accepts PPTX/PPT/PDF; sending remains an explicit user action.
- Cooperative docking on the WinUI thread before first show, cached AppWindow before SetParent, embedded titlebar/backdrop guards, stable host container and resizing.
- Separate profile/instance key, no standalone tray or autostart, parent-death shutdown, owned-process cleanup/reconnect. Toast identifiers and activator CLSID separated from official Unigram.
- User-provided API ID/hash loaded from a DPAPI-protected export, without copying the account database or its key. Cold launch of the bundled child redirects to ServiceCenter.
- CountryBox glyph renamed to avoid Country.Emoji markup collision.
- Debug-only offline fixtures require an explicit flag, bridge and fresh UnigramProbe-GUID profile. Release contains no fixture client.
- WinUI CsWinRT 3 projection now consumes the project's own MIT Win2D source-build WinMD; packaged native Win2D is replaced with that build.

- 0.24.0 adds a song conversion action for an authorized PPT or PPTX attachment. The host opens a local conversion preview after the existing message identity and permission checks.
- 0.22.0 adds a separate Music command for user-selected audio, video attachments and YouTube links. Existing save restrictions and message revalidation also apply to this destination.
- 0.21.0 adds operator-selected attachments, YouTube and message notes to Materials. Outbound material sharing opens the native recipient picker and requires a user choice.

BridgeProtocol.cs and CommandProtocol.cs are linked from ../ServiceCenter/Telegram/Unigram. Preserve the relative layout in source distributions. Native TDLib uses upstream Libraries/tdjson/tdjson.patch against the pinned submodule; its ABI differs from ServiceCenter 0.7 and must remain in this separate process.

Debug and Release builds and offline integration checks pass. Real embedded input, menus, selected-group search, byte-identical original import, recipient selection without sending, theme rebuild, graceful shutdown and recovery were tested. Live account authorization/sending, calling and Windows 10 remain unverified. This is an independent adaptation, not an official Telegram product.

Never package API credentials, Telegram profiles, downloaded user attachments or developer fixture data. Preserve upstream/dependency notices. See the enclosing project's SOURCE-BUILD.md for reproducible preparation and source pins.
