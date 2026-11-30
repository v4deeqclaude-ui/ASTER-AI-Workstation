# ASTER Local Model Installation and Validation 1.0

## Purpose

This document defines the safe, repeatable procedure for adding and comparing local Ollama models on the ASTER development laptop. It does not claim that any model has been downloaded or run on the user's computer.

## Known hardware baseline

Last user-provided diagnostic (must be refreshed before model execution):

- Windows 11 Home
- Intel Core i5-1240P
- 16 GB RAM
- Intel Iris Xe integrated graphics
- Ollama 0.40.19
- Installed model: `qwen3:1.7b`
- Free RAM at that diagnostic: approximately 5.92 GB
- Free disk at that diagnostic: approximately 104.57 GB

The measurements are historical, not live. Re-check before each installation or inference test.

## Candidate models

| Role | Ollama tag | Published model size | Notes |
|---|---|---:|---|
| Existing fallback | `qwen3:1.7b` | already installed | Preserve; do not remove |
| Primary candidate | `qwen3.5:4b` | about 3.3–4.0 GB | Q4_K_M is about 3.3 GB; text and image input |
| Independent alternative | `gemma3:4b` | about 3.4 GB | Text and image input |
| Optional high-memory candidate | `qwen3.5:9b` | about 6.6–7.6 GB | Do not prioritize on a 16 GB laptop |

Official model pages:

- https://ollama.com/library/qwen3.5
- https://ollama.com/library/gemma3
- https://github.com/ollama/ollama/releases

## Ollama version policy

The last diagnostic reported Ollama 0.40.19. The official Ollama release page lists 0.40.19 as the latest release as of 2026-11-30. Do not reinstall or update it if the live machine still reports 0.40.19 and the model APIs work.

If the live version is older, inspect official release notes and confirm that the update preserves the existing model store before updating. Never delete or relocate the Ollama model directory as part of a routine update.

## Safe installation sequence

1. Confirm the live Ollama version and API availability.
2. Confirm `qwen3:1.7b` is still installed.
3. Check available disk space. Keep at least 12 GB free before pulling both 4B candidates.
4. Pull only `qwen3.5:4b`.
5. Confirm it appears in `ollama list` and `/api/tags`.
6. Re-check free RAM before loading it.
7. Test only if at least 6.5 GiB of physical RAM is available. If less is available, defer inference testing rather than forcing the model to load.
8. Record first-token latency, total latency, generated tokens, tokens/second, and available RAM before/after.
9. Allow the model to finish and verify the machine remains responsive.
10. Repeat the process for `gemma3:4b), one model at a time.
11. Keep `qwen3:1.7b` installed as a fallback.
12. Do not test the 9B candidate unless a fresh diagnostic shows at least 11 GiB available RAM and the user has no critical workloads running.

Downloading a model and loading it into memory are separate operations. A successful download does not prove that inference is safe or performant on this laptop.

## Benchmark behavior

`windows-wpf/scripts/Measure-OllamaPerformance.ps1` now includes `gemma3:4b` among its default candidates.

The benchmark:

- does not download or delete models;
- refuses to start if `/api/ps` reports a model already loaded, so it does not unload a model started by the user or another application;
- checks which candidates are already installed;
- checks available RAM before each model and skips a model if its configured memory threshold is not met;
- checks model metadata before requesting Qwen thinking mode;
- runs one candidate at a time, keeps that candidate available for its test cases, then requests unload with `keep_alive=0`;
- verifies through `/api/ps` that the tested model is no longer loaded before proceeding to the next candidate;
- stops if another model appears during the benchmark or if unload cannot be verified;
- saves JSON and CSV reports to the desktop;
- reports timing and resource metrics separately from human-reviewed answer quality.

The script only unloads a model after it has started testing that candidate. It does not unload arbitrary models found in Ollama.

The 4B benchmark threshold is 6.5 GiB of available physical RAM. The previous diagnostic showed approximately 5.92 GB free, so a fresh measurement is required; if the same amount is still available, the benchmark should skip the 4B inference tests.

## Model comparison rubric

Use identical prompts and settings where the model supports the same capabilities. Review answers for:

- Russian-language clarity and correctness;
- instruction following;
- logic and arithmetic;
- multi-step planning;
- code correctness;
- explanation of technical problems;
- consistency across repeated prompts;
- image understanding, tested separately with the same image;
- latency and token throughput;
- memory use and stability.

Do not rank models using speed alone. Record unsupported capabilities rather than treating them as failures.

## Current implementation findings

At commit `d3951ee22d916736862b68037d06fdca9a133181`:

- ASTER already has model lifecycle monitoring.
- Automatic model unload defaults to disabled.
- The model selector currently routes between configured Qwen models only.
- The current defaults are `qwen3.5:4b` for fast requests and `qwen3.5:9b` for deep requests.
- The selector only chooses models that are already installed.
- The selector uses conservative RAM thresholds (6.5 GiB for the fast candidate and 11 GiB for the deep candidate).
- Gemma 3 is not yet a first-class route in the chat model selector.
- The chat request client sends the `think` option for Qwen3 models; non-Qwen models must be checked for supported request options before routing them through that client.

Do not add Gemma to the automatic router until its request compatibility, capability handling, fallback behavior, and tests are implemented.

## Verification status at document creation

- GitHub CI for commit `d3951ee22d916736862b68037d06fdca9a133181`: successful.
- ASTER Connect security tests: 5 passed.
- ASTER intelligence tests: 259 passed.
- Windows x64 publish: successful.
- Local installation of Qwen3.5 4B: not verified.
- Local installation of Gemma 3 4B: not verified.
- Local inference performance: not verified.
- GPU offload on Intel Iris Xe: not verified.

## Recovery and rollback

- Keep the existing Ollama model store intact.
- Keep `qwen3:1.7b` installed.
- Do not overwrite ASTER settings without a backup.
- If a new model fails, return the ASTER configured model to `qwen3:1.7b`.
- Do not enable automatic model unloading as a workaround for memory pressure.
- If Ollama fails after an update, restore the previous installer/version only through the official release process and preserve the model directory.

## Download helper

The guarded downloader is available at `windows-wpf/scripts/Install-ASTERLocalModels.ps1`.

Run it from a normal, non-elevated PowerShell session:

```powershell
$script = Join-Path $env:USERPROFILE "Downloads\Install-ASTERLocalModels.ps1"
Invoke-WebRequest -Uri "https://raw.githubusercontent.com/v4deeqclaude-ui/ASTER-AI-Workstation/feature/aster-local-model-validation-1.0/windows-wpf/scripts/Install-ASTERLocalModels.ps1" -OutFile $script
powershell.exe -NoProfile -ExecutionPolicy Bypass -File $script
```

The repository copy should first be downloaded from the current development branch. The script:

- permits only the two reviewed tags (`qwen3.5:4b` and `gemma3:4b`);
- checks Ollama CLI and API availability;
- checks at least 12 GB free on the model-store drive;
- pulls missing models one at a time;
- verifies each model appears in Ollama's installed-model catalogue;
- stops on the first failure;
- does not run inference, unload models, remove existing models, update Ollama, or change Windows settings.

The script is syntax-checked by GitHub Actions. This is not equivalent to executing it on the user's laptop.
