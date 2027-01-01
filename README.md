# FalCam

FalCam is an editor for the TopGun views of Falcon BMS 4.38, the four fixed cameras around each aircraft. You fly a camera around the 3D model and frame the shot instead of typing numbers into the aircraft file.

![Four views on an F-16, shown as wireframe cameras](images/free-look.png)

[Download the latest version](../../releases/latest)

## What it does

- Shows any aircraft with its BMS model and textures, and its four views as pictures and wireframe cameras.
- Lets you frame a view by flying: the mouse aims, the wheel sets the FOV.
- Keeps your views in a library, with categories. Any view can go into any slot of any aircraft.
- Lists the stock views of BMS beside your own, and comes with 55 views for the F-16.
- Shows weapons, gear, canopy, chocks and covers, so you can see what will be in the shot.
- Writes only the camera numbers. The rest of the aircraft file stays as it is, and every file is backed up first.

## Installing

You need 64-bit Windows 10 or 11, Falcon BMS 4.38 and a graphics card with Direct3D 11.

Download `FalCam.exe` from [Releases](../../releases/latest), put it anywhere and run it. There is no installer. The exe isn't signed, so Windows may warn you the first time.

## Your first view

1. Type part of an aircraft's name at the top left and press Enter.
2. Press **N**. The mouse now aims the camera, W A S D, Shift and Ctrl move it.
3. Press **Enter** (or free the mouse with Tab and click **Keep**), give it a name, and choose a **Slot**.
4. Close BMS and click **Apply**.
5. Start BMS. In flight, Ctrl+9 shows the TopGun view and Alt+0 goes to the next one (keys of the "Full" key file).

![A close view of the tail through the camera](images/camera-edit.png)

![A close view of the signature on the fuselage](images/signature.png)

The aircraft in the pictures wears the Turkish "Hançerler" F-16 skin by Syntax.

## The library

It shows only views for the type of aircraft on screen, for example the F-16. Untick **Only F-16** to see all of them.

![The library with the stock views folded and Syntax' Views open](images/library.png)

Two groups come after your own views:

- **Stock views** holds the views BMS ships. Aircraft of one type mostly share theirs, so each different one is listed once. If you've applied your own view over a stock one, the original comes from FalCam's backup.
- **Syntax' Views** holds 55 views for the F-16: cockpit, gear, refuelling, targeting pod, missiles, weapon release and more.

Views in these two groups can be put in a slot like your own, but not changed. To change one, open it and press Enter to save your version, or choose **More > Save to library**.

## Weapons and states

The **Setup** tab changes only what you see in FalCam. Nothing of it is written to BMS. Click a station, type a weapon and press Enter. A rack comes full; **Quantity** changes how many hang on it. The list holds what BMS allows on that station.

![A parked F-16 with weapons](images/setup.png)

## Sharing views

**Packs** under the library exports the views in sight to a `.falcam` file. To add a pack, drop it on the window. Imported views never replace yours. A pack holds names, numbers and small pictures, no BMS files.

## After a BMS update

An update can overwrite your views. FalCam notices at the next start and offers to put yours back. Views you never changed stay as the update left them.

## Keys

| Key | Free look | Camera edit |
|---|---|---|
| Mouse | select, double-click opens a view; hold the right button to look around | aim, after a click in the picture or Tab |
| W A S D, Shift, Ctrl | fly, up, down | the same |
| Wheel | speed | FOV |
| Alt + wheel | speed | speed |
| Q, E | | roll |
| N | new view | |
| Tab | edit the selected slot | free the mouse |
| M | | mirror to the other side |
| F | frame the aircraft or the selected camera | |
| Delete | clear the selected slot | |
| Enter, Esc | | keep, discard |
| Ctrl+Z, Ctrl+Y | undo, redo | |

## Building

With the .NET 8 SDK or newer: `dotnet build`. `tools/publish.ps1` runs the tests and makes the single exe.

## Licence

GPL-3.0. See [NOTICES.md](NOTICES.md) for the code and libraries FalCam uses. FalCam isn't made or supported by Benchmark Sims.
