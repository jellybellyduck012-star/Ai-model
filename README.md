# Ai-model — native Windows edition

Original 903,424-parameter decoder-only transformer, trained from scratch; no Ollama, external pretrained model, cloud API, browser, or WebView. The repository includes the actual Float32 model weights and byte-pair tokenizer. The WinForms client embeds both into one executable.

## Run on Windows 10/11

Download the Windows executable from [Releases](https://github.com/jellybellyduck012-star/Ai-model/releases) when a successful release build is available, or clone/download this repository and double-click **Build-and-run.cmd**. This uses the .NET Framework compiler already present on standard Windows 10/11 installations; it does not download packages or model weights. If that Windows component is missing, the script exits rather than downloading anything. The finished **build/Ai-model.exe** is a native desktop application (managed Windows Forms, not a browser), and can run on Windows with .NET Framework 4.5+ without other project files.

The initial 128-token context, four-layer, four-head model is a very small research checkpoint. It can generate text independently, but often produces gibberish and incorrect answers, including on simple questions. It is not yet a capable general assistant. No canned responses are passed off as model output.

Chats are stored in %LOCALAPPDATA%/Ai-model/chats.json. The application does not use networking. Enter sends; Shift+Enter inserts a newline; Stop cancels generation. The interface deliberately has no advanced settings.

## Model and training

model/config.json contains the architecture, BPE merges and named tensor layout. model/weights-*.bin are consecutive pieces of the original little-endian Float32 weights, in lexicographic order. See training/ for continued training and export. Model weights are not fetched at runtime.

## Verification

Build.cmd compiles the app and runs its native self-test (tokenizer, reference logits, bounded context, cancellation, and generation). The reference logits are from the original model's independent JavaScript inference implementation. The tests check computation, not conversational accuracy.

Do not commit private chat history or unlicensed training data to this public repository.
