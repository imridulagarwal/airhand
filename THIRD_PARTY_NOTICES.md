# Third-party notices

Airhand is an independent project. It is not made or endorsed by OpenAI, Anthropic or Microsoft.

The setup file contains these parts. Their full licence texts are in the folder `licenses`.

| Part | From | Licence |
|---|---|---|
| Codex app-server and code-mode host 0.180.0, unmodified | [openai/codex](https://github.com/openai/codex) | Apache 2.0 |
| whisper.cpp and ggml b5907, unmodified | [ggml-org/whisper.cpp](https://github.com/ggml-org/whisper.cpp) | MIT |
| Whisper `small` model, quantized | [OpenAI Whisper](https://github.com/openai/whisper), converted by [ggerganov](https://huggingface.co/ggerganov/whisper.cpp) | MIT |
| llama.cpp b13810, unmodified | [ggml-org/llama.cpp](https://github.com/ggml-org/llama.cpp) | MIT; its OpenMP library: Apache 2.0 with LLVM exception |
| .NET 10 runtime | [Microsoft](https://github.com/dotnet/runtime) | Microsoft .NET Library licence; its source: MIT |

Models aren't in the setup file. The app downloads the one you choose from Hugging Face, and shows its licence. The suggested one, [Qwen3.5 4B](https://huggingface.co/unsloth/Qwen3.5-4B-GGUF), quantized by Unsloth, is under Apache 2.0.

## Opensky

The list of Codex settings that turn off its own tools, the instruction for passing pictures through code,
and the idea of borrowing the pointer briefly follow [Opensky](https://github.com/saadkamal/opensky).

MIT License. Copyright (c) 2026 Saad Kamal and Opensky contributors.

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
documentation files (the "Software"), to deal in the Software without restriction, including without limitation
the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and
to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of
the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO
THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF
CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS
IN THE SOFTWARE.
