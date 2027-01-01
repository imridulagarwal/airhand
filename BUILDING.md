# Build Airhand

Everything stays inside the project folder. Nothing is installed.

## 1. Get the parts

They aren't in this repository, because they are big and have their own licences. Unpack them so that these files exist:

| Part | Version | Where it must be |
|---|---|---|
| [.NET SDK](https://dotnet.microsoft.com/download/dotnet/10.0), x64 binaries (zip) | 10.0.405 | `tools\dotnet\dotnet.exe` |
| [llama.cpp](https://github.com/ggml-org/llama.cpp/releases), Windows x64 Vulkan | b13810 | `tools\llama\llama-server.exe` and its DLLs |
| [whisper.cpp](https://github.com/ggml-org/whisper.cpp/releases), `whisper-bin-x64.zip` | ggml b5907 | `tools\whisper\Release\whisper-server.exe` and its DLLs |
| [Whisper small, `ggml-small-q5_1.bin`](https://huggingface.co/ggerganov/whisper.cpp/tree/main) | | `tools\models\ggml-small-q5_1.bin` |
| [Codex app-server](https://github.com/openai/codex/releases), Windows x64 | 0.180.0 | `tools\codex\codex-app-server-x86_64-pc-windows-msvc.exe` |
| Codex code-mode host, same page, renamed | 0.180.0 | `tools\codex\codex-code-mode-host.exe` |
| [Inno Setup](https://jrsoftware.org/isdl.php), only for the setup file | 7.1.1 | `tools\inno\ISCC.exe` |

To work on the local AI without downloading a model in the app, put `model.gguf`, `mmproj.gguf` and `model.txt` (its name) in `tools\models\built-in`.

## 2. Build

```powershell
.\dev.ps1 -Restore
```

Later `.\dev.ps1` is enough. The program is in `src\bin\Release\net10.0-windows`. It needs `DOTNET_ROOT` to point to `tools\dotnet`.

| Command | What it does |
|---|---|
| `.\dev.ps1 -Test` | Tries mouse, keyboard and drawing on a practice window. Leave the mouse alone meanwhile |
| `.\dev.ps1 -Ask "..."` | Sends a request about the practice window to ChatGPT. Uses your plan |
| `.\dev.ps1 -Setup` | Makes `dist\Airhand-Setup-<version>.exe` |

The program has tests of its own, each with the name of a file for the results:

| Switch | Tests |
|---|---|
| `--voicetest <file>` | Rules, keys, tasks, memory and activity, without AI. Needs a microphone |
| `--braintest <file>` | How well the local model sorts requests. With `- recall` at the end: its memory |
| `--waketest <file> a.wav b.wav` | Whether the wake phrase is heard in recordings. Names that start with `no` must not match |
| `--tasktest <file> "one;wait;two"` | Requests from start to end. Files are saved beside the results |
| `--barshot <folder>` | Draws the windows with made-up data, for the pictures in the README |

To try the app like a new user, set `AIRHAND_HOME` to an empty folder before you start it. Settings, history and models then go there.

## 3. Make a release

Change the version in `src\Airhand.csproj` and `installer\Airhand.iss`, then run `-Setup` and the tests. The name is in `src\Product.cs`.

Where to find what: [ARCHITECTURE.md](ARCHITECTURE.md).
