# Device test checklist — electronic signing (Stage 3 gate 7)

This is a manual checklist. It has **not** been run: it needs the real pilot devices, the company VPN and the company
sign-in (identity provider with MFA), none of which exist in the development environment. Automated tests cover the
same flow in desktop Chromium only (`frontend/e2e/stage3.spec.ts`, phone-sized window, mouse).

Record for each run: date, tester, device model, OS version, browser version, network (office Wi-Fi / mobile VPN), result.

## Devices

| # | Device | Input | Browser |
|---|---|---|---|
| 1 | iPhone (current iOS and one version back) | finger | Safari |
| 2 | iPad + Apple Pencil | pen and finger | Safari |
| 3 | Android phone (one Samsung, one other) | finger and stylus if it has one | Chrome |
| 4 | Windows laptop or tablet with pen | pen and mouse | Edge, Chrome |
| 5 | Desktop PC | mouse | Edge, Chrome |

## For every device

Use a synthetic test document of at least 3 pages, with one landscape page.

1. **Open** "My actions → To sign → Read and sign". All pages appear; text is sharp; scrolling is smooth; the marked
   "Your signature" spot is in the right place on the right page (compare with the admin's placement on a desktop).
2. **Portrait and landscape**: rotate the device on the reading screen. Pages re-fit; the spot stays on the same place on the paper.
3. **Signature pad**: draw a signature. The line follows the finger/pen without lag or offset; the page does not scroll
   or zoom while drawing; palm on the screen (tablet with pen) does not add strokes.
4. **Rotate while signing**: draw half a signature, rotate, finish. The first half is not stretched or moved.
5. **Clear** empties the pad; **Next** stays disabled until there is real ink.
6. **Confirm sheet**: the preview looks like what was drawn; document, version and stage are right; **Sign** is disabled until the intent box is ticked.
7. **Identity confirmation**: pressing "Confirm it's you" goes to the company sign-in and comes back to the confirm sheet
   with the drawn signature still there. (Needs the identity provider; see [IT1] in the Stage 3 plan.)
8. **Sign**: "Signed" appears only after the server answers, with the server's time. The document page shows the signer as signed.
9. **Lost connection**: switch to flight mode just before pressing Sign. The screen says the signature is *not confirmed*.
   Switch the network back on and press "Try again": it signs once (check the route shows one signature).
10. **Mobile VPN**: repeat steps 1, 3 and 8 on mobile data through the VPN. Note the time to open a 10-page document.
11. **Saved signature**: Account → My signature → draw and save; sign another document with "Use my saved signature".
12. **Other options**: Return for correction, Hand over, Reject each open, need a reason, and work.
13. **Final PDF**: after the last signature, download the signed PDF on the device. Each signature sits in its spot;
    the last page lists the signatures; Thai names read correctly.

## Admin, desktop and tablet

14. Place signature spots by tapping, dragging and resizing (mouse, finger and pen); and with the keyboard only (page number + position list).
15. Place a spot on the landscape page; check where it lands in the final PDF.

## Known limits to watch for

- Pages containing JPEG 2000 images may not display in the on-screen viewer (the image decoder that needs WebAssembly is switched off); the download still works.
- Very large documents (hundreds of pages) are drawn all at once; note any device that struggles.
- Fine positioning of Thai tone marks on the evidence page (final PDF) uses a simple rule; ask a Thai reader to check names with stacked marks.
