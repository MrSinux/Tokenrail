# Stands in for `codex app-server` in tests: answers initialize, then account/rateLimits/read.
param([string]$Mode = "ok")
$fixture = Join-Path $PSScriptRoot "codex-ratelimits-plus.json"
while ($null -ne ($line = [Console]::In.ReadLine())) {
  $m = $line | ConvertFrom-Json
  if ($m.method -eq "initialize") {
    [Console]::Out.WriteLine('{"id":1,"result":{"userAgent":"fake-codex"}}')
    [Console]::Out.WriteLine('{"method":"skills/changed","params":{}}')
    [Console]::Out.Flush()
  } elseif ($m.method -eq "account/rateLimits/read") {
    if ($Mode -eq "hang") {
      # Lets the test check that this exact process was stopped.
      if ($env:FAKE_CODEX_PIDFILE) { Set-Content -Path $env:FAKE_CODEX_PIDFILE -Value $PID }
      Start-Sleep -Seconds 60
    }
    elseif ($Mode -eq "auth") {
      [Console]::Out.WriteLine('{"id":2,"error":{"code":-32600,"message":"chatgpt authentication required to read rate limits"}}')
    } else {
      $json = (Get-Content -Raw $fixture) -replace "\r?\n", ""
      [Console]::Out.WriteLine('{"id":2,"result":' + $json + '}')
    }
    [Console]::Out.Flush()
  }
}
