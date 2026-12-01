# PostToolUse hook (workshop PC, /ctrlz): logs every command Claude runs, with the Bash tool
# (Git Bash) or the PowerShell tool. Claude Code sends the details of the call as JSON on
# standard input (tool_name, tool_input.command); the hook runs in PowerShell ("shell"), so
# it works with or without Git Bash.
# The log goes to RECOVERY_JOURNAL (a file path) when it is set; otherwise to
# <recovery folder>\notes\commands.jsonl when %USERPROFILE%\Ctrl-Z\current-job.txt holds the
# Windows path of a reachable recovery folder (written by Claude when it creates the folder,
# emptied at the end of the session); otherwise to %USERPROFILE%\Ctrl-Z\journal\commands.jsonl.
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
    if (-not $journal) {
        $jobFile = Join-Path $env:USERPROFILE 'Ctrl-Z\current-job.txt'
        $job = ''
        if (Test-Path -LiteralPath $jobFile) { $job = "$(Get-Content -LiteralPath $jobFile -TotalCount 1 -Encoding UTF8)".Trim() }
        # Only an existing folder: an unmounted destination must not get a stray notes\ folder.
        if ($job -and (Test-Path -LiteralPath $job -PathType Container)) { $journal = Join-Path $job 'notes\commands.jsonl' }
        else { $journal = Join-Path $env:USERPROFILE 'Ctrl-Z\journal\commands.jsonl' }
    }
    [void][System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($journal))
    $line = $entry | ConvertTo-Json -Compress
    # UTF-8 without BOM, one entry per line
    [System.IO.File]::AppendAllText($journal, $line + "`n", (New-Object System.Text.UTF8Encoding($false)))
} catch {
    # deliberately silent
}
exit 0
