# CADability 1.9.1

CADability 1.9.1 is on [nuget.org](https://www.nuget.org/packages/CADability/1.9.1). Patch release: the DXF import decodes the character escapes `\U+XXXX`, so texts and exploded dimensions from programs that encode every character that way are readable again.

> **No recompilation needed.** 1.9.1 is source and binary compatible with 1.9.0: no public API is added, removed or changed.

## Fixes

- **DXF import of texts with `\U+XXXX`** (#589): DXF writes a character as `\U+XXXX`, its UTF-16 code in four hex digits, in any string, and some programs encode every character of a text that way (`\U+0035\U+0034\U+0039` for "549"). The import treated `\U` as an unknown MTEXT format code, dropped it and kept the rest, so a drawing whose dimensions were exploded into lines and MTEXT showed `+0035+0034+0039` instead of `549`, and title blocks were unreadable. TEXT, MTEXT and dimension texts now decode the escape; an incomplete escape such as `\U+00G1` stays as it is.
- **MTEXT format codes without semicolon** (#589): a code with a number (`\H`, `\W`, `\Q`, `\T`, `\A`, `\C`, `\c`) whose terminating semicolon is missing, such as `\Q10GEWICHT`, left the number in front of the text ("10GEWICHT"), or, with a semicolon later in the string, swallowed the text up to it. The number is now skipped together with an optional `x` and an optional semicolon. Codes without a number are handled as before.

## Behaviour changes

- Texts imported from DXF show the characters that `\U+XXXX` stands for instead of `+XXXX`.
- Texts after a numeric MTEXT format code without semicolon keep their content and lose the stray number.

## Package

`CADability.1.9.1.nupkg` contains `CADability.dll` and `CADability.xml` for netstandard2.0, with `ACadSharp.dll` and `ACadSharp.xml` 3.8.49 (FriendsOfCADability fork) embedded, as in 1.9.0. Dependencies are unchanged from 1.9.0. Symbols are on the nuget.org symbol server (`CADability.1.9.1.snupkg`, Source Link).
