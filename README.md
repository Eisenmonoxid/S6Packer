# S6Packer
A simple command line application that unpacks and packs archive files of the game "The Settlers 6 - Rise of an Empire" and its History Edition.  

**This is a full, from the ground up rewrite of [the bba6tool](https://github.com/SettlersDev/bba6tool) originally created by yoq.**

## Usage
- Unpack: Launch the executable with the path to the .bba|.s6map|.s6xmap|.s6savegame|.s6xsavegame file as first argument and the resulting folder as the second argument. 
- Pack: Launch the executable with the path to the folder as the first argument and the path to the .bba|.s6map|.s6xmap file as the second argument.

For example:
```
C:\Settlers\S6Packer.exe "C:\Settlers\Usermap.s6xmap" "C:\Settlers\Usermap_Extracted" -- Unpacks the archive file Usermap.s6xmap into a folder called Usermap_Extracted
C:\Settlers\S6Packer.exe "C:\Settlers\Usermap_Extracted" "C:\Settlers\Usermap.s6xmap" -- Packs the contents of Usermap_Extracted into Usermap.s6xmap
```

- Per default, the application will use `CompressionLevel.SmallestSize` when compressing files. This can take quite a long time on larger archives, so it's possible
to control the setting by using the command line argument `--CompressionLevel:<Level>` where you replace `<Level>` with the corresponding number value for the [CompressionLevel](https://learn.microsoft.com/en-us/dotnet/api/system.io.compression.compressionlevel?view=net-11.0).
- Pass the command line argument `--no-parallel` to disable concurrent processing of files. This will greatly increase the time it takes to unpack/pack archive files.

## Features
- Extracts all data from Settlers 6 .bba|.s6map|.s6xmap|.s6savegame|.s6xsavegame archive files from all releases of the game.
- Packs files into an .bba|.s6map|.s6xmap archive file.
- Supports both Windows and Linux.
- Fixes some errors (like the DateTime of the files being set to zero) of the original tool.
- Adds some interface functions like linking HashTable entries to their File Dictionary offsets or extracting only specified files from an archive.

**Should there be any questions: [Settlers Discord Server](https://discord.gg/7SGkQtAAET).**
