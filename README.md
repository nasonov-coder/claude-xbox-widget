# Claude Game Assist — Xbox-mode widget for Windows 11

Microsoft's **Game assist (beta)** is being retired. This is its Claude-powered replacement: a
dark, Xbox-styled overlay widget that slides in over your game, sees your screen, and answers —
by text or voice — using the **Claude Code CLI (`claude -p`)** you already have installed and
signed into.

```
┌─────────────────────────────┐
│ ● Claude  [GAME ASSIST] 🗑⚙✕ │
│                             │
│   Hey! I'm Claude — your    │
│   in-game assist. 🎮        │
│                             │
│         How do I beat   🖼 │
│         this boss?          │
│                             │
│   Looking at your screen,   │
│   that's Margit. Try…       │
│                             │
│ 🖼 Screenshot attached  ↻ ✕ │
│ 📷 [ Ask me anything ] 🎤 ➤ │
└─────────────────────────────┘
```

## Features

- **Overlay widget** — borderless, topmost panel docked to the right edge, just like Game Assist.
  Summon or hide it any time with a keyboard hotkey (default `Ctrl+Alt+Space`) or a
  **controller chord** (default `Back/View + RB`, works mid-game).
- **Screenshots — Claude sees your game.** When the widget opens it captures the screen *before*
  appearing (so it never photographs itself). The shot is attached to your next message and
  Claude reads it with its `Read` tool. Retake (`↻`/`📷`) hides the widget for a moment and
  recaptures.
- **Powered by `claude -p`** — every message runs the Claude Code CLI in print mode with
  `--output-format json`, and the returned `session_id` is fed back through `--resume`, so the
  whole chat is one continuous conversation (it survives widget restarts too).
- **Voice mode** — `claude -p` itself has no voice input, so the widget does it: tap 🎤 and talk.
  Speech-to-text uses the **speech recognition built into Windows** (the same engine family as
  Windows dictation — *not* Whisper, nothing extra to install or download). Replies to voice
  questions are **spoken aloud** with Windows text-to-speech (toggle in Settings). `Win+H`
  dictation also works in the text box as a fallback.
- **Web-aware** — Claude may use `WebSearch`/`WebFetch` for walkthroughs, builds and patch notes
  (configurable in Settings).
- **History** — the conversation is persisted locally and reloaded on start; 🗑 starts a fresh
  chat, like Game Assist's history view.
- Runs from the **system tray**, single-instance, per-monitor DPI aware.

## Requirements

- Windows 11 (Windows 10 21H1+ should also work)
- [Claude Code CLI](https://claude.com/claude-code) installed and signed in — run `claude` once
  in a terminal to log in; the widget reuses that login
- For voice: **Settings → Privacy & security → Speech → Online speech recognition** turned on,
  and a microphone

## Install

**Option A — download:** grab `ClaudeGameAssist-win-x64` from this repo's GitHub **Actions**
artifacts (built on every push), unzip, run `ClaudeGameAssist.exe`. It's fully self-contained —
no .NET install needed.

**Option B — build it yourself** (needs the .NET 8 SDK):

```powershell
git clone https://github.com/nasonov-coder/claude-xbox-widget
cd claude-xbox-widget
./build.ps1        # -> dist/ClaudeGameAssist.exe
```

To start it with Windows, drop a shortcut to the exe into `shell:startup`.

## Using it

| Action | How |
|---|---|
| Open / hide | `Ctrl+Alt+Space`, or `Back+RB` on the controller, or double-click the tray icon |
| Ask about the screen | Keep the 🖼 chip visible and just ask ("what am I looking at?", "how do I beat this?") |
| Fresh screenshot | 📷 or the chip's ↻ — the widget hides for ~0.3 s and recaptures |
| Voice | 🎤, speak, done — it auto-sends and reads the answer back |
| New chat | 🗑 (clears the resumed `claude` session) |
| Stop a slow answer | **Stop** in the status row |

### Xbox mode / handheld notes

- Works over games in **borderless windowed / windowed** mode (the default on handhelds and in
  the Xbox full-screen experience). Exclusive-fullscreen games may hide the overlay or produce
  black screenshots — switch the game to borderless.
- On handhelds (ROG Ally, Legion Go, …) map the widget's keyboard hotkey to a back paddle in
  Armoury Crate / Legion Space, or use the built-in controller chord — change it in ⚙ Settings
  if `Back+RB` conflicts with your game.
- The Xbox button itself belongs to the Game Bar and can't be remapped from user software.

## How it talks to Claude

Each message spawns:

```
claude [--resume <session_id>] -p \
  --output-format json \
  --append-system-prompt "<gaming copilot persona>" \
  --allowedTools "Read,WebSearch,WebFetch" \
  [--model <model>]
```

- The prompt is written to **stdin** (no shell-escaping issues, works with any text).
- The **working directory is the screenshots folder**
  (`%APPDATA%\ClaudeGameAssist\screenshots`), so Claude's `Read` tool can open the attached
  screenshot without permission prompts. Screenshots are pruned to the last 20.
- A screenshot message is prefixed with `[screenshot: shot_….png]`; the system prompt tells
  Claude to `Read` that file before answering.
- Nothing else is granted: no `Bash`, no `Edit`/`Write` — the widget is read-and-search only
  (change *Allowed tools* in Settings if you want more).

Settings and history live in `%APPDATA%\ClaudeGameAssist\`. Screenshots stay on your machine
and are only ever read by your local `claude` process.

## Troubleshooting

| Symptom | Fix |
|---|---|
| "Claude Code CLI not found" | Install Claude Code, or set the full path to `claude.exe`/`claude.cmd` in ⚙ Settings |
| Auth errors in the reply bubble | Open a terminal, run `claude`, sign in once |
| Voice error about privacy | Turn on **Online speech recognition** (Settings → Privacy & security → Speech) |
| Black screenshot | The game is exclusive-fullscreen — switch to borderless windowed |
| Hotkey does nothing | Another app owns it — pick a different one in ⚙ Settings |
| First reply is slow | Cold CLI start + reading the screenshot; later turns are faster, and a smaller `--model` (e.g. `haiku`) helps |

## Roadmap

- Streamed (token-by-token) replies via `--output-format stream-json`
- Push-to-talk while holding a controller button, and a wake word
- Packaging as a true Game Bar widget (the official widget SDK is UWP-only and effectively
  closed to new third-party widgets, so v1 ships as a standalone overlay that works everywhere,
  including the Xbox full-screen experience)
