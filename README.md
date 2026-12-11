# lumo

Utility programs for Lumo: small tools that support working with Lumo on the
local file system.

## Tools/Filesystem (`fs`)

`fs` is a console tool that writes base64-encoded data to files. It lets Lumo
write any file type without escaping problems: the content is built in memory
as base64, and `fs` decodes it onto disk.

### Parameters

| Parameter | Purpose |
|-----------|---------|
| `-f <file>` | Target file, optionally with subfolders relative to the location of `fs.exe`. Rooted paths and escapes above the exe's folder are rejected. |
| `-d <base64>` | Decode the base64 data and write it to the file in one shot. |
| `-p <base64-chunk>` | Append a base64 chunk (a multiple of 4 characters) to the staging file `<file>.part`; for data that does not fit on a single command line (cmd limit of roughly 8191 characters). |
| `-c` | Commit: decode the staging file, write the result to the target file and remove the staging file. |
| `-r` | Reset: remove the staging file so you can start over. |
| `-x` | Delete the file. By default it goes to the Windows recycle bin. |
| `-b` | Optional flag with `-c` and `-x`: first follow the Gandalf backup cycle (backup in the `backup` subfolder with postfix `yyyy-MM-dd_HHmm`, at most 3 older versions, oldest removed first), then permanently delete the file with `-x -b`. |

Every write is verified: the file on disk must contain exactly as many bytes
as were decoded; otherwise an error is reported.

### Building

```
dotnet publish Filesystem -c Release /p:PublishProfile=FolderProfile
```

Produces a self-contained single-file `fs.exe` for win-x64 (dotnet 10).
