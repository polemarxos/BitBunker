<img src="docs/icon.png" width="96" alt="">

# BitBunker

Folder encryption for Windows, in Greek and English. VB.NET (.NET 10), light and dark theme.

- **Lock a folder**: a whole folder becomes one encrypted `.vault` file. The file is read back and checked before it gets its name. The original folder is only deleted if you ask for it, and only after that check.
- **Unlock**: brings the folder back, or only checks that the file opens and is complete.
- **Hidden drives**: encrypted vaults that open as a drive letter (such as `V:`) or right inside the app. They can lock by themselves after some time, on sleep or with Win+L.
- **Hide in a photo** (steganography): puts encrypted files into the pixels of a photo (saved as PNG), or behind the end of a video or any other file, and takes them out again.

**If you forget the password, nobody can open the files again.** Passwords are never saved.

![Lock a folder](docs/screenshots/en-light-2-lock-filled.png)
![Hidden drives](docs/screenshots/en-light-7-drives.png)

## The driver

Only the drive letter needs one: the free, open-source [WinFsp](https://github.com/winfsp/winfsp). BitBunker downloads its installer once into the `tools` folder next to the app, checks its SHA-256 and lets Windows install it. Everything else works without it.

WinFsp - Windows File System Proxy, Copyright (C) Bill Zissimopoulos.

## How it protects

- AES-256-GCM for the contents, names, sizes and dates. Any change to the encrypted data is noticed.
- The key comes from the password with PBKDF2-SHA256, 600,000 rounds, with a new random salt every time.
- A vault is a normal folder of encrypted files, so it can be backed up or kept in a cloud folder. Every file has its own key. Changing the password takes a moment.
- Hiding in pixels changes a colour value by at most one step, at places only the password gives, and leaves no mark. Statistical analysis may still notice a photo that is filled a lot. Data behind the end of a file is easy for an expert to notice, but not to read.

What it does not do: it cannot protect files while a vault is open, or on a PC with malicious software. The number and rough size of the files in a vault can be seen. An older copy of a whole vault cannot be told from the newest one. It has not been reviewed by outside experts.

## Build

```
dotnet test tests/BitBunker.Tests
dotnet publish BitBunker -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

`BitBunker.exe --selftest <folder>` runs the real windows with sample files, looks for texts that do not fit and saves pictures. Add `drive` to test a real drive letter.
