function Get-Median($values) {
    $s = @($values | Sort-Object)
    if ($s.Count -eq 0) { return 0 }
    $mid = [math]::Floor($s.Count / 2)
    if ($s.Count % 2) { return $s[$mid] }
    return ($s[$mid - 1] + $s[$mid]) / 2
}

function Get-Val($metric, $name) {
    if ($null -eq $metric) { return 0 }
    if ($metric.values) { return $metric.values.$name }
    return $metric.$name
}

$rows = foreach ($ep in "naive", "atomic", "pessimistic", "optimistic") {
    $runs = Get-ChildItem "loadtests/results/$ep-*.json" | ForEach-Object {
        $m = (Get-Content $_ -Raw | ConvertFrom-Json).metrics
        [pscustomobject]@{
            Rps     = Get-Val $m.http_reqs 'rate'
            P95Ok   = Get-Val $m.'http_req_duration{expected_response:true}' 'p(95)'
            P95All  = Get-Val $m.http_req_duration 'p(95)'
            SoldOut = Get-Val $m.sold_out 'count'
            Busy    = Get-Val $m.busy_503 'count'
        }
    }
    [pscustomobject]@{
        Endpoint     = $ep
        Runs         = @($runs).Count
        'Req/s'      = [math]::Round((Get-Median $runs.Rps), 0)
        'p95 ok (ms)'  = [math]::Round((Get-Median $runs.P95Ok), 0)
        'p95 all (ms)' = [math]::Round((Get-Median $runs.P95All), 0)
        'Sold out'   = Get-Median $runs.SoldOut
        '503 busy'   = Get-Median $runs.Busy
    }
}

$rows | Format-Table -AutoSize
$rows | Export-Csv loadtests/results/medians.csv -NoTypeInformation