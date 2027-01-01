# Setup guide

You need one file. Allow 5 minutes, plus the time for the AI download if you want the local AI.

## Before you start

| | Needed |
|---|---|
| Windows | 10 (version 2004 or later) or 11, 64-bit |
| Memory | 16 GB for the suggested local AI. Less is fine with ChatGPT or without AI |
| Disk | 1.5 GB, and about 9 GB free for the local AI (3.4 GB of files, 5 GB must stay free) |
| For files and mail | Microsoft Excel, Word, PowerPoint and the classic Outlook |
| Admin rights | Not needed |

Work computer? Ask your IT team first. Airhand reads the screen, listens for keys and moves the mouse, and security software may object to that.

## 1. Download

Open the [latest release](https://github.com/imridulagarwal/airhand/releases/latest) and download **Airhand-Setup-1.1.0.exe** under *Assets*. Nothing else is needed.

To be sure that the file is the right one, compare its checksum with the one on the release page. In PowerShell:

```powershell
Get-FileHash "$HOME\Downloads\Airhand-Setup-1.1.0.exe"
```

## 2. Install

Run the file. Choose whether it should start when you sign in, and whether you want a shortcut on the desktop. If an older version is running, setup asks to close it. Your settings, history and models stay.

**"Windows protected your PC"** appears because the file isn't signed. If the checksum is right and you want to go on, click *More info*, then *Run anyway*.

**Blocked with no such button?** That is Smart App Control or your company's policy. It has no exception for single apps. Don't turn protection off for this. Wait for a signed version, or build Airhand yourself from the source, which may be blocked too.

## 3. Choose who does the thinking

The first window asks whether you want an open-source AI on your computer or ChatGPT. Nothing is downloaded before you choose, and you can change it later in the settings.

<img src="images/welcome.png" width="520" alt="The three choices at the first start">

### Open-source AI on this computer: private and free

1. Click **Download Qwen3.5 4B**. On a computer with less memory it suggests a smaller model.
2. The models window opens and shows the progress. You can go on working. If you stop it or the internet fails, press Download again: it continues where it ended.
3. The file is checked by itself. When it says that the model is ready, you're done.

### ChatGPT: smarter, uses your plan

1. Click **Sign in with ChatGPT**. Your browser opens OpenAI's page.
2. Sign in there and come back. The bar says that you're signed in.
3. Before the first task, Airhand says what it sends to OpenAI and asks if that's okay.

ChatGPT now does every task. To use it only now and then, open the settings and switch off *Let ChatGPT do every task*.

### Not now

Small commands, financial models and loan schedules work right away.

## 4. Try it

<img src="images/ready.png" width="560" alt="The bar when Airhand is ready">

1. Hold **left Alt** and say "open Excel". Let go.
2. Press **Ctrl+Shift+Space**, type `Create an EMI schedule for a loan of 25 lakh at 8.5 percent for 5 years` and press Enter.
3. Open a web page, hold left Alt and say "scroll down".

| To | Do |
|---|---|
| Talk | Hold left Alt, speak, let go. Esc while you hold it cancels |
| Dictate | Click into a text field, hold right Alt, speak, let go. "New line" and "comma" work |
| See the bar | Tap left Alt |
| Say yes to a question | Press the button, or hold left Alt and say "okay" |
| Type | Ctrl+Shift+Space |
| Pause and go on | The buttons on the bar, or say "pause" and "continue" |
| Stop | Esc twice |
| Settings, models, memory | The gear on the bar, or right-click the icon beside the clock |
| Activity | The chart sign on the bar |

Left Alt doesn't suit you? *Settings, Your keys, Record*, then press the key or keys that you like. If your keyboard needs right Alt for letters such as € or ₹, record another key for dictating or switch it off there.

<img src="images/settings.png" width="460" alt="Settings with themes, keys, model and voice">

## 5. Good first settings

- **Teach it names**, so that it hears them right: *Activity, Memory, Add as names to recognise*.
- **Keep apps private:** *Settings, Private apps*. Write the name of your bank, for example.
- **Make a routine:** say "When I say start my day, open Outlook, Teams and Excel".
- **How often it asks:** *Settings, How I work*. It can show the steps before bigger tasks, before every task or never. Risky steps always wait for your okay.
- **Hands-free:** *Settings, Voice, Listen for "Hey Airhand"*. The microphone is then always on.
- **Claude Code or Codex:** *Settings, Claude, Codex and other AI tools*. Switch it on and run the line for your tool once in a terminal.
- **Hindi:** *Settings, Voice, Hindi*.
- **Claude add-in:** sign in to Claude's pane in Excel, Word or PowerPoint once. Then pick it when Airhand asks who should do a file.

## If something doesn't work

| Problem | Try |
|---|---|
| "I can't hear you yet" | *Windows Settings, Privacy & security, Microphone*: allow desktop apps. Then check that the right microphone is chosen in *System, Sound* |
| It hears wrong words | Pick your language in the settings, add names to the memory |
| "Another app already uses Ctrl+Shift+Space" | Record other keys in the settings |
| The first answer is slow | The model is loading, 10 to 40 seconds. After that it's quicker |
| Everything is slow | Plug in the charger. Look at *Activity, Performance*. If the model takes most of the time, pick a smaller one |
| "The local AI didn't start" | Close big apps to free memory, or pick a smaller model. Security software may block `llama-server.exe` |
| The download stops | Press Download again. 5 GB must stay free on that drive |
| It can't click in one app | That app may run as administrator. Windows doesn't allow it there |

Still stuck? *Settings, History, Open the detailed log* shows what happened. [Open an issue](https://github.com/imridulagarwal/airhand/issues) and describe it. The log contains your own requests, so don't paste it whole.

## Without internet

Setup also takes the model from a folder. On another computer, download `Qwen3.5-4B-Q4_K_M.gguf` and `mmproj-F16.gguf` from [Hugging Face](https://huggingface.co/unsloth/Qwen3.5-4B-GGUF/tree/main). Make a folder `local-ai` beside the setup file, and in it:

- `model.gguf`: the first file, renamed
- `mmproj.gguf`: the second file, renamed
- `model.txt`: with the text `Qwen3.5 4B`

Then run the setup.

## Update

Airhand tells you when there is a newer version. Download the new setup and run it. It keeps everything.

## Remove

*Windows Settings, Apps, Installed apps, Airhand, Uninstall*. Three folders stay, so that you can come back. Delete them if you don't want that:

- `%APPDATA%\Airhand`: settings
- `%LOCALAPPDATA%\Airhand`: history, memory, routines
- `Airhand models` in your user folder: downloaded models, several GB
