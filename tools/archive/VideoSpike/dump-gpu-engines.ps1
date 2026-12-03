$samples = (Get-Counter '\GPU Engine(*)\Utilization Percentage').CounterSamples
$names = @{}
foreach ($s in $samples) {
  $key = 'other'
  if ($s.Path -match 'engtype_([^\)]+)\)') {
    $key = $matches[1]
  }
  if (-not $names.ContainsKey($key)) { $names[$key] = 0 }
  $names[$key] += [double]$s.CookedValue
}
$names.GetEnumerator() | Sort-Object Name | ForEach-Object { "{0,-24} {1}" -f $_.Key, [math]::Round($_.Value, 2) }
