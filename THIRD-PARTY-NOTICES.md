# Third-party data

## English word frequency list

`src/WinSpace.Core/Data/frequency_dictionary_en_82_765.txt`

From the SymSpell project by Wolf Garbe, https://github.com/wolfgarbe/SymSpell, MIT licence.
The list combines Google Books Ngram frequencies with the SCOWL word list.
WinSpace uses only this data file; its spelling-correction code is WinSpace's own,
based on the symmetric-delete idea that SymSpell describes.

> MIT License, Copyright (c) 2025 Wolf Garbe.
> Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
> associated documentation files, to deal in the Software without restriction, subject to including
> this copyright and permission notice. THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND.

## Common misspellings

`src/WinSpace.Core/Data/common_misspellings.txt`

From Wikipedia, "Lists of common misspellings/For machines",
https://en.wikipedia.org/wiki/Wikipedia:Lists_of_common_misspellings/For_machines,
by Wikipedia contributors, licensed under CC BY-SA 4.0 (https://creativecommons.org/licenses/by-sa/4.0/).
Changes: only the `typo->fix` lines were kept, with surrounding spaces trimmed.

## Harper grammar checker

`src/WinSpace.App/Tools/harper-ls.exe`

Harper v3.4.0 by Automattic, https://github.com/Automattic/harper, licensed under the Apache License 2.0
(https://www.apache.org/licenses/LICENSE-2.0). The official, unmodified Windows build
`harper-ls-x86_64-pc-windows-msvc.zip` (SHA-256 07b1eed553827cc98483b7fc15da018ee76bd357b977ab04f3c07d9de820ede9)
from the project's GitHub releases. WinSpace runs it as a hidden helper process over standard input/output.

## LLamaSharp and llama.cpp (Improve writing, trial)

`runtimes/win-x64/native/*` and `LLamaSharp.dll`

LLamaSharp 1.1.2 (https://github.com/SciSharp/LLamaSharp) and the llama.cpp / ggml CPU libraries it ships
(https://github.com/ggml-org/llama.cpp), both licensed under the MIT License. Used unmodified from the
`LLamaSharp` and `LLamaSharp.Backend.Cpu` NuGet packages; llama.cpp's image library (mtmd) is left out of releases.

## Qwen2.5 1.5B Instruct writing model (not bundled)

Downloaded only when you first use Improve, from https://huggingface.co/Qwen/Qwen2.5-1.5B-Instruct-GGUF:
the official, unmodified `qwen2.5-1.5b-instruct-q4_k_m.gguf` (SHA-256 6a1a2eb6d15622bf3c96857206351ba97e1af16c30d7a74ee38970e434e9407e)
by the Qwen team, Alibaba Cloud, licensed under the Apache License 2.0 (https://www.apache.org/licenses/LICENSE-2.0).
WinSpace refuses a download that doesn't match this checksum. It is stored in `%LOCALAPPDATA%\WinSpace\models`
and runs on the CPU of your own PC; text never leaves it.
