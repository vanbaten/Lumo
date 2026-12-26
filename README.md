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
| `-f <file>` | Target file. A relative name resolves against the location of `fs.exe` (not the working directory). **An absolute path is accepted when it lies below the exe's own folder** (issue #9); escapes above it and sibling folders that merely share a prefix are rejected. |
| `-d <base64>` | Decode the base64 data and write it to the file in one shot. Can be combined with `-b` (backup of the previous version first) and `-n` (dry-run). **Payloads above 30000 characters are refused** (issue #11): the Windows command line itself fails around 32k with an opaque WinError 206 before `fs.exe` even starts, so near that ceiling the `-p`/`-c` route is the correct answer. |
| `-o -p <base64-chunk>` | **Start a fresh staging series**: delete any existing staging buffer `<file>.part`, then append this chunk. Use this as the FIRST chunk of a series, after a broken series, or whenever `-s` shows a stale buffer. |
| `-p <base64-chunk>` | Append a base64 chunk (a multiple of 4 characters) to the staging file `<file>.part`, for continuation of a series started with `-o -p`. **Appending onto an existing buffer without `-o` is refused** (issue #10: silent appends onto a stale buffer corrupt the target); start a fresh series with `-o -p` or reset with `-r`. |
| `-c` | Commit: decode the staging file, write the result to the target file and remove the staging file. If the staged data is not valid base64, the staging file is left intact; use `-r` to reset it. Can be combined with `-b` and `-n`. The physical target size on disk is verified against the decoded byte count inside the tool itself (issue #12); a mismatch aborts with exit code 1 and both numbers in the message. |
| `-r` | Reset: remove the staging file so you can start over. |
| `-x` | Delete the file; the move goes to the Windows recycle bin. Combining `-x` with `-b` is rejected. Supports `-n`. |
| `-s` | Status: report the Gandalf backup situation for the file (how many backups, their names) **and the staging situation** (characters buffered in `<file>.part`) without changing anything. Same backup report as `-n -b` but always permitted. |
| `-b` | Optional flag with `-d`, `-c` and `-n`: first follow the Gandalf backup cycle (backup in the `backup` subfolder with postfix `yyyy-MM-dd_HHmm`, at most 3 older versions, oldest removed first). With `-n -b` on an existing file the dry-run additionally reports the current backup status instead of changing anything. |
| `-n` | Dry-run with `-d`, `-c` and `-x`: reports what would happen (bytes to write, backup that would be made, delete mode) without writing, backing up or deleting anything. Useful for announcing actions to the administrator beforehand. |

Every write is verified and atomic: the decoded data is first written to a
temporary `<file>.tmp`, verified there, and then moved into place — a crash
can never leave a half-written target file, and the target must contain
exactly as many bytes as were decoded; otherwise an error is reported. The
physical size of the target on disk is checked again after the move, so a
silent truncation or duplication on disk aborts the command (issue #12).

### Size limits (issue #11)

- A single cmd line holds roughly 8191 characters; the Windows `CreateProcess`
  ceiling is about 32k. `-d` payloads above **30000 characters** are refused by
  `fs.exe` itself, with a pointer to the chunking route.
- For larger content, split the base64 into chunks of at most ~7000 characters
  and stage them with `-o -p` (first chunk, fresh series) plus plain `-p`
  (continuation chunks), then commit with `-c`.
- Refused `-p` appends onto an existing staging buffer protect against the
  partial-buffer corruption from issue #10; `-r` clears the buffer for a fresh
  start and `-s` shows the current buffer size.

### Building

```
dotnet publish Filesystem -c Release /p:PublishProfile=FolderProfile
```

Produces a self-contained single-file `fs.exe` for win-x64 (dotnet 10).

### Testing

The core logic of `fs` is covered by unit tests in `Tools/Filesystem.Tests`
(xUnit). The testable internals (`DecodeBase64`, `ValidateChunk`,
`WriteVerified`, `MakeBackup`, `GetBackupStatus`, `VerifyWrittenSize`,
`TargetPathResolver.Resolve`, `CommandLimits`) are exposed to the test
project via `InternalsVisibleTo`.

```
dotnet test Tools/Filesystem.Tests
```

Run the tests before merging any change to `Program.cs`; existing behaviour
(base64 handling, chunk validation, atomic writes with size verification, the
Gandalf backup cycle) is asserted there. Note that `-x` without `-b` uses the
Windows recycle bin and is not covered by automated tests.
