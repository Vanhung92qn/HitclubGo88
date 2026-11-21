// The three cc30 versions whose client keeps its symbols in an atlas alone (docs/THIET-KE-ADMIN-SLOT.md §8.1): each frame as its .plist
// (TexturePacker format 3, copied byte for byte beside the atlas in public/<version>/) says it — x, y, w, h of the trimmed frame in the
// atlas (w × h unrotated; a rotated frame lies h × w, turned a quarter clockwise), whether it is rotated, its offset from the source's
// centre (y up) and the source's size. Made from the .plist files by the admin Slot lane; the page draws a frame with CSS.

export interface AtlasFrame { x: number; y: number; w: number; h: number; rotated: boolean; ox: number; oy: number; sw: number; sh: number }

export interface Atlas { src: string; width: number; height: number; frames: Readonly<Record<string, AtlasFrame>> }

export const ONG_DO_ATLAS: Atlas = {
  src: '/ongdo/StaticSymbols.png',
  width: 1000,
  height: 1000,
  frames: {
    '2': { x: 0, y: 0, w: 200, h: 200, rotated: false, ox: 0, oy: 0, sw: 200, sh: 200 },
    '3': { x: 200, y: 0, w: 200, h: 200, rotated: false, ox: 0, oy: 0, sw: 200, sh: 200 },
    '4': { x: 400, y: 0, w: 200, h: 200, rotated: false, ox: 0, oy: 0, sw: 200, sh: 200 },
    '5': { x: 600, y: 0, w: 200, h: 200, rotated: false, ox: 0, oy: 0, sw: 200, sh: 200 },
    '6': { x: 800, y: 0, w: 200, h: 200, rotated: false, ox: 0, oy: 0, sw: 200, sh: 200 },
    '7': { x: 0, y: 200, w: 200, h: 200, rotated: false, ox: 0, oy: 0, sw: 200, sh: 200 },
    '8': { x: 200, y: 200, w: 144, h: 130, rotated: false, ox: 0, oy: 0, sw: 144, sh: 130 },
    '9': { x: 344, y: 200, w: 144, h: 130, rotated: false, ox: 0, oy: 0, sw: 144, sh: 130 },
    'A': { x: 488, y: 200, w: 200, h: 200, rotated: false, ox: 0, oy: 0, sw: 200, sh: 200 },
    'B': { x: 688, y: 200, w: 144, h: 130, rotated: false, ox: 0, oy: 0, sw: 144, sh: 130 },
    'C': { x: 400, y: 800, w: 144, h: 130, rotated: false, ox: 0, oy: 0, sw: 144, sh: 130 },
    'K': { x: 544, y: 800, w: 200, h: 200, rotated: false, ox: 0, oy: 0, sw: 200, sh: 200 },
  },
}

export const TAY_DU_ATLAS: Atlas = {
  src: '/taydu/StaticSymbols.png',
  width: 894,
  height: 512,
  frames: {
    '2': { x: 455, y: 1, w: 132, h: 116, rotated: true, ox: 1, oy: 6, sw: 200, sh: 200 },
    '3': { x: 401, y: 281, w: 120, h: 132, rotated: false, ox: -2, oy: -4, sw: 200, sh: 200 },
    '4': { x: 687, y: 395, w: 100, h: 116, rotated: false, ox: 0, oy: 3, sw: 200, sh: 200 },
    '5': { x: 355, y: 141, w: 136, h: 96, rotated: true, ox: -1, oy: 3, sw: 200, sh: 200 },
    '6': { x: 801, y: 1, w: 74, h: 90, rotated: true, ox: -1, oy: 3, sw: 200, sh: 200 },
    '7': { x: 801, y: 79, w: 78, h: 86, rotated: true, ox: 0, oy: 3, sw: 200, sh: 200 },
    'B': { x: 653, y: 267, w: 124, h: 118, rotated: true, ox: 0, oy: 2, sw: 200, sh: 200 },
    'C': { x: 575, y: 1, w: 120, h: 130, rotated: false, ox: 0, oy: 0, sw: 200, sh: 200 },
    'D': { x: 279, y: 147, w: 72, h: 138, rotated: false, ox: 0, oy: 7, sw: 200, sh: 200 },
    'E': { x: 555, y: 403, w: 128, h: 106, rotated: false, ox: 0, oy: 2, sw: 200, sh: 200 },
    'J': { x: 379, y: 447, w: 62, h: 88, rotated: true, ox: -1, oy: 3, sw: 200, sh: 200 },
    'K': { x: 1, y: 309, w: 150, h: 122, rotated: true, ox: -1, oy: 1, sw: 200, sh: 200 },
    'K_FG': { x: 1, y: 1, w: 142, h: 150, rotated: false, ox: 2, oy: 15, sw: 200, sh: 200 },
    'Q': { x: 471, y: 417, w: 80, h: 94, rotated: false, ox: 0, oy: 3, sw: 200, sh: 200 },
    'R': { x: 137, y: 155, w: 146, h: 138, rotated: true, ox: 0, oy: 1, sw: 200, sh: 200 },
  },
}

export const TU_THAN_THU_ATLAS: Atlas = {
  src: '/tuthanthu/StaticSymbols.png',
  width: 512,
  height: 1016,
  frames: {
    '2': { x: 149, y: 705, w: 146, h: 126, rotated: false, ox: 0, oy: 0, sw: 200, sh: 200 },
    '3': { x: 1, y: 717, w: 146, h: 126, rotated: false, ox: 0, oy: 0, sw: 200, sh: 200 },
    '4': { x: 1, y: 845, w: 146, h: 126, rotated: true, ox: 0, oy: 0, sw: 200, sh: 200 },
    '5': { x: 129, y: 845, w: 146, h: 126, rotated: true, ox: 0, oy: 0, sw: 200, sh: 200 },
    'K': { x: 1, y: 149, w: 148, h: 142, rotated: false, ox: 1, oy: -8, sw: 200, sh: 200 },
    'T': { x: 257, y: 833, w: 146, h: 126, rotated: true, ox: 0, oy: 0, sw: 200, sh: 200 },
    'X': { x: 151, y: 151, w: 148, h: 128, rotated: false, ox: -1, oy: 0, sw: 200, sh: 200 },
    'Y': { x: 301, y: 151, w: 148, h: 128, rotated: false, ox: 0, oy: 0, sw: 200, sh: 200 },
    'Z': { x: 175, y: 1, w: 148, h: 164, rotated: true, ox: 0, oy: 18, sw: 200, sh: 200 },
  },
}
