# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at http://mozilla.org/MPL/2.0/.

# Dot-source this file to retry Microsoft Store Developer CLI calls that fail intermittently.
function Invoke-MsStoreWithRetry {
  param(
    [string]$Name,
    [scriptblock]$Action,
    [int]$MaxAttempts = 5
  )
  for ($attempt = 1; $attempt -le $MaxAttempts; $attempt++) {
    if ($attempt -gt 1) {
      $delaySeconds = 30 * ($attempt - 1)
      Write-Information -InformationAction Continue -MessageData "Waiting $delaySeconds seconds before attempt $attempt of $MaxAttempts for $Name..."
      Start-Sleep -Seconds $delaySeconds
    }
    $output = & $Action
    if ($LASTEXITCODE -eq 0) {
      return $output
    }
    Write-Information -InformationAction Continue -MessageData "::warning::$Name failed with exit code $LASTEXITCODE (attempt $attempt of $MaxAttempts). Output: $($output | Out-String)"
  }
  Write-Information -InformationAction Continue -MessageData "::error::$Name failed after $MaxAttempts attempts."
  exit 1
}
