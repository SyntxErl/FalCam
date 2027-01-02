Test version for Linux. On Windows, stay with [1.0.0](https://github.com/SyntxErl/FalCam/releases/latest).

- Fixed: under Wine the 3D view showed an error (`E_NOTIMPL`, `GetMinFeatureLevel`) instead of the aircraft.
- If the 3D view cannot start, FalCam says so in a sentence and keeps the details in `errors.txt`.

It has not been tried on Linux yet. Tried on Windows with the same way of drawing that it uses under Wine.

**To test:** run `FalCam.exe` in the same Wine prefix as Falcon BMS and choose an aircraft. Your views, settings and backups are kept.

**Please report** whether the aircraft and the small pictures show up, with your distribution, Wine or Proton version and graphics card. If it fails, add `errors.txt` from **Options > Data folder**.

**Needs** Falcon BMS 4.38 and Direct3D 11.

SHA-256: `@SHA256@`
