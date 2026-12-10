# Third-party notices

The following third-party component is bundled with ShareX WinKey Patcher and retains its own license. The GPL-3.0-only license for the original patcher code does not replace third-party license terms.

## Mono.Cecil

- Project: https://github.com/jbevain/cecil
- Upstream license: https://github.com/jbevain/cecil/blob/master/LICENSE.txt
- License: MIT
- Included as `lib/Mono.Cecil.dll` and embedded in the compiled patcher.

```text
Copyright (c) 2008 - 2015 Jb Evain
Copyright (c) 2008 - 2011 Novell, Inc.

Permission is hereby granted, free of charge, to any person obtaining
a copy of this software and associated documentation files (the
"Software"), to deal in the Software without restriction, including
without limitation the rights to use, copy, modify, merge, publish,
distribute, sublicense, and/or sell copies of the Software, and to
permit persons to whom the Software is furnished to do so, subject to
the following conditions:

The above copyright notice and this permission notice shall be
included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,
EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE
LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION
OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION
WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

## ShareX

- Project: https://github.com/ShareX/ShareX
- Upstream license: https://github.com/ShareX/ShareX/blob/develop/LICENSE.txt

ShareX is a separate application distributed under its own license. This repository provides a utility that modifies a locally installed copy; it does not distribute patched ShareX assemblies. The ShareX name and related branding are acknowledged for identification. No affiliation or endorsement is claimed, and no independent rights to third-party trademarks or artwork are granted by the patcher license.

The provenance and redistribution permissions of the existing `assets/logo.png` and `ShareX_Icon.ico` must be verified separately before claiming that those assets are covered by the project's license.

## Distribution

Preserve this notice and the project's LICENSE when redistributing the patcher. Future builds embed both documents as resources; binary release packages should also include both documents in readable form and provide the corresponding source for the released version as required by GPLv3.
