param(
  [int]$Seconds = 25,
  [string]$Out = "gpu-sample.csv"
)

# GPU sampling: Windows "GPU Engine" performance counters (summed per engine type, machine-wide)
# plus nvidia-smi (dGPU utilization / VRAM).
$records = [System.Collections.Generic.List[object]]::new()
$deadline = (Get-Date).AddSeconds($Seconds)

while ((Get-Date) -lt $deadline) {
  $engine = @{}
  try {
    $counterSamples = (Get-Counter '\GPU Engine(*)\Utilization Percentage' -ErrorAction Stop).CounterSamples
    foreach ($sample in $counterSamples) {
      $key = 'other'
      if ($sample.Path -match 'engtype_([^\)\\]+)') {
        $key = $matches[1]
      }
      if (-not $engine.ContainsKey($key)) {
        $engine[$key] = 0.0
      }
      $engine[$key] += [double]$sample.CookedValue
    }
  } catch {
  }

  $nvUtil = ''
  $nvMem = ''
  try {
    $nv = (& nvidia-smi --query-gpu=utilization.gpu,memory.used --format=csv,noheader,nounits -i 0) -split ','
    $nvUtil = $nv[0].Trim()
    $nvMem = $nv[1].Trim()
  } catch {
  }

  $records.Add([pscustomobject]@{
    time           = (Get-Date).ToString('HH:mm:ss')
    nvUtil         = $nvUtil
    nvMemMB        = $nvMem
    videoDecode    = [math]::Round($engine['videodecode'], 1)
    videoProcess   = [math]::Round($engine['videoprocessing'], 1)
    copy           = [math]::Round($engine['copy'], 1)
    compute        = [math]::Round($engine['compute'], 1)
    threeD         = [math]::Round($engine['3d'], 1)
  })

  Start-Sleep -Milliseconds 500
}

if ($records.Count -gt 0) {
  $records | Export-Csv -Path $Out -NoTypeInformation -Encoding UTF8
  $records | Format-Table -AutoSize
} else {
  Write-Host "no samples collected"
}
