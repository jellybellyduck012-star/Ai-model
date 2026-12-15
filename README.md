# Ai-model — native Windows edition

Original 903,424-parameter decoder-only transformer, trained from scratch; no Ollama, external pretrained model, cloud API, browser, or WebView. The repository includes the actual Float32 model weights and byte-pair tokenizer. The WinForms client embeds both into one executable.

## Run on Windows 10/11

Download the Windows executable from [Releases](https://github.com/jellybellyduck012-star/Ai-model/releases) when a successful release build is available, or clone/download this repository and double-click **Build-and-run.cmd**. This uses the .NET Framework compiler already present on standard Windows 10/11 installations; it does not download packages or model weights. If that Windows component is missing, the script exits rather than downloading anything. The finished **build/Ai-model.exe** is a native desktop application (managed Windows Forms, not a browser), and can run on Windows with .NET Framework 4.5+ without other project files.

The four-layer, four-head model has a 128-token context. Chat quality is improved by training the actual transformer on an original conversational curriculum, including multi-turn examples and common spelling errors. It is still a small model and can make mistakes outside the tested cases. No canned responses are passed off as model output. A source checkout with the original checkpoint may still generate poor replies until the validated weights are committed.

Chats are stored in %LOCALAPPDATA%/Ai-model/chats.json. The application does not use networking. Enter sends; Shift+Enter inserts a newline; Stop cancels generation. The classic light-gray interface has a compact toolbar, conversation list and chat pane, inspired by the Unity 2018 Personal editor.

## Model and training

model/config.json contains the architecture, BPE merges and named tensor layout. model/weights-*.bin are consecutive pieces of the original little-endian Float32 weights, in lexicographic order. See training/ for continued training and export. Model weights are not fetched at runtime.

## Verification

Build.cmd compiles the app and runs its native self-test (tokenizer, reference logits, bounded context, cancellation, and generation). The original golden logits are retained for the initial checkpoint; fine-tuned checkpoints carry independent PyTorch reference logits. The release workflow runs training and checks greetings, identity questions, spelling errors, follow-up turns and a few simple factual questions before publishing a tested standalone executable. It commits the validated weights to the repository after the native tests pass. Python and PyTorch are build-time training dependencies only; the executable has no runtime downloads.

Do not commit private chat history or unlicensed training data to this public repository.
