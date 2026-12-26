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
