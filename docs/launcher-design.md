# Native launcher design

Codex Dock is an account picker for up to two Codex windows. The user asked
for styling consistent with Codex and photos from the signed-in profiles.

Light palette: canvas #FFFFFF, subtle surface #F9F9F9, text #0D0D0D,
secondary #6E6E6E, border #E5E5E5, hover #F3F3F3. Dark palette: canvas #212121,
subtle surface #171717, text #ECECEC, secondary #B4B4B4, border #424242,
hover #303030. The main action reverses foreground/background. These choices
follow the observed Desktop neutral palette; they do not depend on copied CSS.

Type: native Segoe UI and Segoe UI Semibold, with 20pt title, 11pt account
names, and 9–10pt supporting text. Vendor fonts are not redistributed.

Layout: a header with Add account, an Accounts label and visible two-slot
counter, then full-width clickable account rows. Each row shows the actual
account photo, display name, email, and window state. Clicking the photo, name,
email, status, or row surface opens/focuses that account window. Enter and Space
work on the focused row. A small options menu provides Refresh account and
Quit account. No separate Open, Rename, or Photo buttons remain.

The footer explains background behavior. Native titlebar colors follow the
selected palette. The initial window fits all loaded rows, with a 640 logical
pixel client width. Resizing keeps options inside the row and uses vertical
scrolling when needed. The executable ships with .NET Framework's PerMonitorV2
configuration and a Windows 10/11 compatibility manifest. Actual movement
between monitors with different DPI settings still needs acceptance testing.

Review: the initial blue palette and four-button row did not match Codex.
The first owner-painted native Button also produced rendering artifacts.
The revised controls draw their entire surface without native button chrome.
Names and photos now come from the logged-in identity, and internal migration
labels do not appear in the account rows. Each row paints its photo, name,
email, and status on one surface; no child label/photo rectangles remain on
hover. The separate options button draws a proper three-dot glyph. Menus use
the same palette. Account opening updates immediately and ignores duplicate
activation while busy. Alt+Space remains a system shortcut. Slow identity or
photo requests run independently of process/window status updates.

Avatar selection follows Desktop: prefer `profile_details.profile_picture_url`
from the current profile, then the current user's `picture`. Cache these
locally against an account/user fingerprint. A changed sign-in must never reuse
another identity's cached avatar. The taskbar composes this same photo on the
left of the installed app glyph; notification overlays keep their normal side.
