<img src="docs/icon.png" width="96" alt="">

# BitBunker

Folder encryption for Windows, in Greek and English. VB.NET (.NET 10), light and dark theme.

- **Hidden drives**: encrypted vaults that open as a drive letter (such as `V:`) or right inside the app. They can lock by themselves after some time, on sleep or with Win+L, and all at once with a key combination (`Ctrl+Alt+L`).
- **Second password** for a vault: opens other, harmless files, for when someone makes you open it.
- **.sec Viewer**: encrypted `.sec` folders from a phone, opened read-only as a drive or in the app, or copied straight into a vault without an unencrypted copy on the disk.
- **Hide in a file** (steganography): puts encrypted files into an ordinary photo, song or video that still opens normally, and takes them out again.

| | Inside it | At the end of the file |
|---|---|---|
| Photos (JPG, PNG, BMP) | in the pixels, saved as PNG | yes |
| Sound (MP3, WAV, FLAC, M4A, OGG...) | in the sound, saved as FLAC | yes |
| Video (MP4, MKV, MOV, AVI...) | in the film's sound; the picture is copied unchanged, saved as MKV | yes |
| Any other file | no | yes |

**If you forget the password, nobody can open the files again.** Passwords are never saved.

![Hidden drives](docs/screenshots/en-light-7-drives.png)

## Tools

Both are downloaded once, when needed, into the `tools` folder next to the app, and checked with SHA-256:

- [WinFsp](https://github.com/winfsp/winfsp), a free driver, only for the drive letter. Windows installs it and asks for permission.
- [ffmpeg](https://ffmpeg.org) ([build](https://github.com/BtbN/FFmpeg-Builds)), only for hiding inside sound and video.

WinFsp - Windows File System Proxy, Copyright (C) Bill Zissimopoulos.

Opening `.sec` folders is based on what the open source tool [sec-decryptor](https://github.com/OK111/sec-decryptor) (OK111, MIT licence) found out about the format; its code is not included. In newer folders the file names use an encryption that is not known yet, so the files get new names by their type, such as `Video 1.mp4`. Their contents are complete. The format has no seal, so BitBunker cannot notice a damaged `.sec` file.

## How it protects

- AES-256-GCM for the contents, names, sizes and dates. Any change to the encrypted data is noticed.
- The key comes from the password with PBKDF2-SHA256, 600,000 rounds, with a new random salt every time.
- A vault is a normal folder of encrypted files, so it can be backed up or kept in a cloud folder. Every file has its own key. Changing the password takes a moment.
- Hiding inside changes a colour value or a sound sample by at most one step, at places only the password gives, and leaves no mark. Statistical analysis may still notice a file that is filled a lot. Data behind the end of a file is easy for an expert to notice, but not to read.

What it does not do: it cannot protect files while a vault is open, or on a PC with malicious software. The number and rough size of the files in a vault can be seen. An older copy of a whole vault cannot be told from the newest one. It has not been reviewed by outside experts.

About the second password: every vault has room for two, and an unused place holds random data, so the key file does not tell whether there is one. Someone who studies the encrypted folder can still see that it takes more space than the files shown, or that its files changed at other times. It helps against a person who makes you open the vault, not against an examination of the disk.

## If the PC shuts down with a vault open

On a normal shutdown the vault locks itself. After a crash or a power cut it is locked too, because the key was only in memory. Everything is written to the disk encrypted, every few seconds; only a file that was being saved at that very moment can be incomplete.

## Build

```
dotnet test tests/BitBunker.Tests
dotnet publish BitBunker -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

`BitBunker.exe --selftest <folder>` runs the real windows with sample files, looks for texts that do not fit and saves pictures. Add `drive` to test a real drive letter.
