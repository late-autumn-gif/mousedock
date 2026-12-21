# Third-party notices

## QQ icon

The settings header uses the [QQ silhouette from Simple Icons v14.15.0](https://github.com/simple-icons/simple-icons/blob/14.15.0/icons/qq.svg), distributed under [CC0-1.0](https://github.com/simple-icons/simple-icons/blob/14.15.0/LICENSE.md). The QQ trademark belongs to Tencent.

## Coopanion motion and JavaScript runtime

- Coopanion v0.2.23, Copyright Pal-AI-Lab and contributors. The original
  [body.js and rig.js](https://github.com/Pal-AI-Lab/Coopanion/tree/v0.2.23/packages/cortico-world-desktop-pet/web/kit)
  are licensed under AGPL-3.0-or-later. The MouseDock bridge is in the same
  source directory as the vendored scripts and their [license](src/MouseDock/Assets/Coopanion/Motion/LICENSE).
- The sweat drop and orbiting star outlines in the character renderer follow
  [Coopanion v0.2.23's whale figure](https://github.com/Pal-AI-Lab/Coopanion/blob/v0.2.23/packages/cortico-world-desktop-pet/web/whale/figure.js).
  The original figure and its model are embedded as `whale-figure.js` and
  `whale-model.json`. The same figure supplies the six drag/dizzy facial
  textures in `WhaleFace/`. The original figure
  credits 上善无形 for 溟月 and ZipZipPipe for the DeepSeek maid adaptation.
- [Jint 4.16.3](https://github.com/sebastienros/jint/tree/v4.16.3) is covered by
  its [BSD-2-Clause notice](src/MouseDock/Assets/Coopanion/Motion/Jint-LICENSE.txt).
- [Acornima 1.7.0](https://github.com/adams85/acornima/tree/401bd62d8aeb9f7cbe7b6147937a87e0c71747a8)
  is covered by its [BSD-3-Clause notice](src/MouseDock/Assets/Coopanion/Motion/Acornima-LICENSE.txt).

## MouseDock 1.0.2 reference (a different author's program)

The six receiver profiles and portions of their request/response rules
were adapted in ReferenceProfiles, ReferenceBatteryProtocol and
VendorProtocol.Reference. The ATK identity catalog and command fields are
now sourced from ATK HUB 3.2.28 device manifests and its COMPX codec.

The current Sora V2 battery transaction in SoraV2BatteryProtocol is based on
Ninjutso's official NinjaForce driver. The historical receiver profile
remains attributed here.

The earlier X23SE adaptation used the reference's FREQ scheme-A rules.
The current packet encoder, decoder, and six X23 product mappings are
implemented from EWEADN E HUB's FREQ protocol and catalog evidence.
Historical compatibility transaction rules remain attributed here.
Physical-device equivalence has not been verified locally.
The supplied reference binary identifies its license as follows. The original
application and its binary/runtime are not included in this distribution.

MIT License

Copyright (c) 2026 MouseDock contributors

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## Halo Battery protocol references

The 1.0.2 distribution also attributes battery protocol references to
https://github.com/HeyOkay/HaloBattery and includes this MIT notice.
No HeadsetControl code or helper is incorporated by this six-profile port.

MIT License

Copyright (c) 2026 Halo Battery contributors

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## Historical compatibility behavior

The current tests construct synthetic reports directly. The earlier oracle
fixtures and generation tool remain available in Git history. The six exact
receiver profiles and VT9S V2 short-report charging interpretation still
retain historical compatibility rules.

## NAudio.Wasapi / NAudio.Core 2.2.1

Unmodified libraries used for Windows audio endpoint discovery and controls. Project: https://github.com/naudio/NAudio/tree/v2.2.1 . NuGet copyright: Copyright Mark Heath 2023. The upstream MIT notice follows.

Copyright 2020 Mark Heath

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.



CoreAudio wrapper acknowledgement (NAudio MMDevice / PropertyStore):

Copyright (C) 2007 Ray Molenkamp

This source code is provided 'as-is', without any express or implied
warranty. In no event will the authors be held liable for any damages
arising from the use of this source code or the software it produces.

Permission is granted to anyone to use this source code for any purpose,
including commercial applications, and to alter it and redistribute it
freely, subject to the following restrictions:
1. The origin of this source code must not be misrepresented; you must not
   claim that you wrote the original source code. If you use this source code
   in a product, an acknowledgment in the product documentation would be
   appreciated but is not required.
2. Altered source versions must be plainly marked as such, and must not be
   misrepresented as being the original source code.
3. This notice may not be removed or altered from any source distribution.


## MouseDock DB227 device and protocol reference

The DB227 release supplied under the MouseDock contributors' MIT license provided
device identities, protocol fields and compatibility catalog entries for this
port. The copyright and full MIT license for MouseDock contributors are reproduced
above. The supplied executable's SHA-256 was
7715b269d0dcb9d0400f8b56775d86d4c7a60430709693506582dbc8bef59286.
