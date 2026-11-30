# PostToolUse hook (workshop PC, /ctrlz): logs every command Claude runs.
# Claude Code sends the details of the call as JSON on standard input.
# The log goes to RECOVERY_JOURNAL (a file path, e.g. <recovery folder>\notes\commands.jsonl)
# when it is set, otherwise to %USERPROFILE%\Ctrl-Z\journal\commands.jsonl.
# This script never fails: it must not block the session.

try {
    # Claude Code sends UTF-8; the console default (OEM code page) would garble accents.
    [Console]::InputEncoding = New-Object System.Text.UTF8Encoding($false)
    $raw = [Console]::In.ReadToEnd()
    if (-not $raw) { exit 0 }
    $call = $raw | ConvertFrom-Json

    $entry = [ordered]@{
        ts      = (Get-Date).ToString('yyyy-MM-ddTHH:mm:sszzz')
        tech    = $env:RECOVERY_TECH
        job     = $env:RECOVERY_JOB
        host    = $env:COMPUTERNAME
        mode    = 'bench'
        session = $call.session_id
        cwd     = $call.cwd
        tool    = $call.tool_name
        # A BitLocker recovery key (8 groups of 6 digits) never reaches a log.
        command = ([string]$call.tool_input.command) -replace '\d{6}([- ]?\d{6}){7}', '[recovery key removed]'
    }

    $journal = $env:RECOVERY_JOURNAL
    if (-not $journal) { $journal = Join-Path $env:USERPROFILE 'Ctrl-Z\journal\commands.jsonl' }
    [void][System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($journal))
    $line = $entry | ConvertTo-Json -Compress
    # UTF-8 without BOM, one entry per line
    [System.IO.File]::AppendAllText($journal, $line + "`n", (New-Object System.Text.UTF8Encoding($false)))
} catch {
    # deliberately silent
}
exit 0
