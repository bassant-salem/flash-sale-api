param([int]$Runs = 5)

$endpoints = "naive", "atomic", "pessimistic", "optimistic"
New-Item -ItemType Directory -Force -Path loadtests/results | Out-Null
$results = @()

foreach ($ep in $endpoints) {
    for ($i = 1; $i -le $Runs; $i++) {
        docker compose exec -T postgres psql -U flashsale -d flashsale -c "update sale_inventory set available = 100; delete from orders;" *> $null
        k6 run -e ENDPOINT=$ep --summary-export "loadtests/results/$ep-$i.json" loadtests/checkout.js *> $null
        $orders = (docker compose exec -T postgres psql -U flashsale -d flashsale -t -A -c "select count(*) from orders;").Trim()
        $avail  = (docker compose exec -T postgres psql -U flashsale -d flashsale -t -A -c "select available from sale_inventory;").Trim()
        $results += [pscustomobject]@{ Endpoint = $ep; Run = $i; Orders = $orders; Available = $avail }
        Write-Host "$ep run $i -> orders=$orders available=$avail"
    }
}

$results | Export-Csv loadtests/results/summary.csv -NoTypeInformation
$results | Format-Table