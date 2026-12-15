# Continue training

The desktop app itself has no Python or PyTorch dependency. Training is a separate developer activity.

Install Python and a compatible PyTorch build for your GPU. Use the included example data for a smoke test; it is deliberately tiny and is not sufficient for good conversation.

```
python training/train.py --data training/example.jsonl --steps 100 --batch 4
```

This starts from the actual bundled checkpoint, trains assistant response tokens, saves a resumable training checkpoint, and exports a new bundle to training/exported. To continue with optimizer state use --resume and a larger total --steps. For raw-text pretraining pass --mode pretrain with JSONL objects containing a text field. For chat tuning use JSONL objects containing messages (role/content). Use --validation with separately held-out examples. For larger models start fresh using --fresh --dim 384 --layers 8 --heads 6 --context 512. That changes architecture, so previous weights cannot be reused.

For the bundled conversational curriculum, run `python training/improve_chat.py`. This trains the actual model, checks basic dialogue and writes a checkpoint with independent reference logits. The main-branch Windows workflow runs this process automatically and commits the weights only after the native executable passes its tests. For other checkpoints, preserve the original bundle, supply new independent reference logits and update tests if the tokenizer changes before building.

The training sample is original illustrative data; it is not claimed to be the full original corpus. Use licensed, consented data and keep personal data out of the repository. The original checkpoint's optimizer state is not included; training resumes from model weights with a fresh optimizer on first run.
