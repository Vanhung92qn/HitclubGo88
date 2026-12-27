// Known client defects of the phone flow (e2e/genb-phone-flow.mjs), excused by their exact signature on their exact build — the lead,
// 27/12, answering package 4 of ticket 03: the flow's own checks must stay strict, and an uncaught error that is not one of these, or one
// of these on a build not named here, still fails the phase.
//
// A build is named by BOTH its commit (build-info.json) and the table of sha256 of the files the site serves — genb-local.mjs prints the
// two at the start of every run and hands them on as E2E_CLIENT_COMMIT and E2E_CLIENT_TABLE. The same commit built again has another
// table and nothing excused, as LOG_DEVICE_DEFECT does in genb-flow.mjs: a new build is red until someone looks at it and names it here.
//
// Both defects are the client lane's to patch (ticket 04). REMOVE a build from an entry when that build carries the patch — never widen a
// signature to make a run green.
//   LY1  the loyalty tab of the account popup, patched in package Z (client ca3035044 Go88, a6ade9fa9 Hitclub): a build with that patch
//        must be clean, so no such build is named here.
//   HT1  replies of the account popup land after the phone popup destroyed it (hideWithoutAnimation() destroys by default), and they write
//        to nodes that are gone — three shapes of the one defect, all in [H] T627 / [G] T626 at the same lines:
//          • the safe's balance labels in the postSafeLoad callback (PopupUserInfo.ts:361-379, the write at :367);
//          • the authenticator's QR, synchronously (LayerUserSecurityEAuthen.ts:135-146 → showQRCode :147-160, the write at :158);
//          • the same QR a moment later, when the image finishes loading and its onload writes the sprite (:150-155, the write at :154).
//            The picture loads after sprQR is gone, so this one can fire on a run where the synchronous write got through.
//        Not patched in package Z; ticket 04 took the defect on 27/12, gave it the name HT1, and patches it in the package after Z.

/** The signature of each known defect: the text of a page error, as Playwright's pageerror gives its first four stack lines. */
export const SIGNATURES = {
  LY1: (text) =>
    text.includes("Cannot read properties of null (reading 'length')") && text.includes('clearMilestoneItems'),
  HT1: (text) =>
    (text.includes("Cannot read properties of null (reading 'node')") && text.includes('showQRCode'))
    || (text.includes("Cannot set properties of null (setting 'spriteFrame')") && text.includes('.onload ('))
    || (text.includes("Cannot set properties of null (setting 'string')") && text.includes('onreadystatechange')),
};

/** `<commit> <table>` of a build the lead has looked at, to the defects excused on it. */
export const KNOWN_DEFECTS = new Map([
  // hitclub-2612, released 26/12 — the build both portals serve today (go88-2612 below).
  ['5ae4efb7b8da40632ed9662b429c95f28407ade8 423e43711caa82ca9402e00b7c53ccf2f2210a6a6cef9e7c8024339db183ad4b', ['LY1', 'HT1']],
  ['7be4e0f3e07f304b4e2721b8ab67e850a6cf7377 8b8d66dfe2b08efffd0f64c8934134271884774982afaef5219a746d3f71aa39', ['LY1', 'HT1']],
  // hitclub-2712 and go88-2712: package Y, built 27/12, waiting for the owner's word. Package Z's LY1 patch is not in them.
  ['fa790affae2793f85ded700d561372fbaae52ac9 51a3ad2cb6f490c348a3890aa774a9d3eaa712fde216bd7b83eb73c126c023cb', ['LY1', 'HT1']],
  ['e0ac4b3df1abd5f66628291b976a16190ae50cf5 36dc8171192731f35c8a65d9a2c6daa6d5fc646ced960e0315ce35a8e3289d0b', ['LY1', 'HT1']],
  // hitclub-2712z: package Z, built 27/12. It carries the LY1 patch (client a6ade9fa9), so LY1 is NOT excused on it — the phase must go
  // red if the loyalty tab still throws. HT1's patch (client 34676a127) is in the package after Z, so it is still excused here.
  ['e8e90d79ebc2db06a4d14e8309bfe79921e28f19 b8977a4caefb511cbb838d1a1fcaa9b122833e9e14e67111637610ea1292846f', ['HT1']],
  // go88-2712z: the same package on Go88, built the same day. LY1's patch (client ca3035044) is in it, HT1's (client b4352a54e) is not.
  ['dfe04d110b9a71b6e2391b8d5ea5737453032d9a f4365153303acca3fd15d367c4484a94b6a7ad1d1bc93d91000819164cd26bc2', ['HT1']],
]);

/** The defect this page error is, on this build — null when the phase must fail for it. */
export function excuseOf(commit, table, text) {
  const excused = KNOWN_DEFECTS.get(`${commit} ${table}`);
  if (!excused || typeof text !== 'string') {
    return null;
  }

  return excused.find((key) => SIGNATURES[key](text)) ?? null;
}
