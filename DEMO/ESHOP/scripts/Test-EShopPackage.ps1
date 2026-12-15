#Requires -Version 7.0

function Assert-EShopPackageInfo {
    param(
        [Parameter(Mandatory)] $Info,
        [Parameter(Mandatory)][string] $ExpectedAppVersion,
        [Parameter(Mandatory)][string] $ExpectedCommitSha,
        [Parameter(Mandatory)][string] $ExpectedPricingVersion,
        [Parameter(Mandatory)][string] $ExpectedSlotRole
    )

    if ($Info.pricingSource -cne 'NuGet package' -or
        $Info.pricingVersion -cne $ExpectedPricingVersion -or
        $Info.version -cne $ExpectedAppVersion -or
        $Info.gitSha -ine $ExpectedCommitSha -or
        $Info.slotRole -cne $ExpectedSlotRole) {
        throw 'The packaged application reported an unexpected package, assembly, version, or commit identity.'
    }
}

function Assert-EShopBasketQuote {
    param([Parameter(Mandatory)][string] $Html)

    $item = '<tr\b(?=[^>]*\bdata-basket-sku\s*=\s*["'']ESH-001["''])(?=[^>]*\bdata-quantity\s*=\s*["'']1["''])[^>]*>'
    if (-not [regex]::IsMatch($Html, $item, 'IgnoreCase') -or
        [regex]::Matches($Html, '\bdata-basket-sku\s*=', 'IgnoreCase').Count -ne 1) {
        throw 'The package-mode basket did not contain exactly one ESH-001 item.'
    }

    $quote = [ordered]@{ sku = 'ESH-001'; quantity = 1; promoCode = 'FREESHIP10' }
    foreach ($entry in @(
        @{ Name = 'discount'; Expected = '10.83' },
        @{ Name = 'shipping'; Expected = '12.00' },
        @{ Name = 'total'; Expected = '117.46' }
    )) {
        $pattern = '\bdata-' + $entry.Name + '\s*=\s*["'']([^"'']+)["'']'
        $match = [regex]::Match($Html, $pattern, 'IgnoreCase')
        if (-not $match.Success -or $match.Groups[1].Value -cne $entry.Expected) {
            throw "Unexpected package-mode basket $($entry.Name)."
        }
        $quote[$entry.Name] = $match.Groups[1].Value
    }
    return [pscustomobject]$quote
}

function Assert-EShopCoreAssembly {
    param(
        [Parameter(Mandatory)][string] $SelectedPath,
        [Parameter(Mandatory)][string] $ShippedPath
    )

    if (-not (Test-Path -LiteralPath $SelectedPath -PathType Leaf) -or
        -not (Test-Path -LiteralPath $ShippedPath -PathType Leaf)) {
        throw 'The selected or shipped Core assembly is missing.'
    }
    $selectedHash = (Get-FileHash -LiteralPath $SelectedPath -Algorithm SHA256).Hash
    $shippedHash = (Get-FileHash -LiteralPath $ShippedPath -Algorithm SHA256).Hash
    if ($selectedHash -cne $shippedHash) {
        throw 'The shipped Core assembly differs from the selected package.'
    }
    return [pscustomobject]@{
        Sha256 = $shippedHash
        Version = [Reflection.AssemblyName]::GetAssemblyName($SelectedPath).Version.ToString(3)
    }
}

function Test-EShopPackage {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string] $Archive,
        [Parameter(Mandatory)][string] $SelectedCoreAssembly,
        [Parameter(Mandatory)][string] $WorkDirectory,
        [Parameter(Mandatory)][string] $AppVersion,
        [Parameter(Mandatory)][string] $CommitSha,
        [Parameter(Mandatory)][string] $CorePackageVersion,
        [Parameter(Mandatory)][string] $CorePackageFeed
    )

    . (Join-Path $PSScriptRoot 'EshopDemoHttp.ps1')
    $extracted = Join-Path $WorkDirectory 'package-smoke'
    [IO.Compression.ZipFile]::ExtractToDirectory($Archive, $extracted)
    $core = Assert-EShopCoreAssembly -SelectedPath $SelectedCoreAssembly `
        -ShippedPath (Join-Path $extracted 'Contoso.eShop.Core.dll')
    $application = Join-Path $extracted 'Contoso.eShop.Web.dll'
    if (-not (Test-Path -LiteralPath $application -PathType Leaf)) {
        throw 'The deployment ZIP does not contain Contoso.eShop.Web.dll.'
    }

    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    try {
        $listener.Start()
        $port = $listener.LocalEndpoint.Port
    }
    finally { $listener.Stop() }
    $base = [Uri]"http://127.0.0.1:$port/"
    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
    $start.ArgumentList.Add($application)
    $start.WorkingDirectory = $extracted
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.CreateNoWindow = $true
    $start.Environment.Clear()
    foreach ($name in @('PATH', 'PATHEXT', 'SystemRoot', 'windir', 'DOTNET_ROOT', 'DOTNET_ROOT_X64', 'DOTNET_ROOT_ARM64', 'DOTNET_ROOT(x86)')) {
        $value = [Environment]::GetEnvironmentVariable($name, 'Process')
        if ($value) { $start.Environment[$name] = $value }
    }
    $start.Environment['HOME'] = $WorkDirectory
    $start.Environment['USERPROFILE'] = $WorkDirectory
    $start.Environment['TEMP'] = $WorkDirectory
    $start.Environment['TMP'] = $WorkDirectory
    $start.Environment['TMPDIR'] = $WorkDirectory
    $start.Environment['ASPNETCORE_ENVIRONMENT'] = 'Production'
    $start.Environment['ASPNETCORE_URLS'] = $base.AbsoluteUri
    $start.Environment['EShop__DataPath'] = $extracted
    $start.Environment['EShop__StateDataPath'] = Join-Path $WorkDirectory 'package-smoke-state'
    $slotRole = 'smoke-' + [guid]::NewGuid().ToString('N')
    $start.Environment['App__SlotRole'] = $slotRole

    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $start
    $probeSession = $null
    $basketSession = $null
    $output = $null
    $errors = $null
    $started = $false
    try {
        if (-not $process.Start()) { throw 'Could not start the packaged application.' }
        $started = $true
        $output = $process.StandardOutput.ReadToEndAsync()
        $errors = $process.StandardError.ReadToEndAsync()
        $probeSession = New-EShopHttpSession -BaseUri $base -NoProxy
        $probeSession.Client.Timeout = [TimeSpan]::FromSeconds(1)
        $info = $null
        $deadline = [DateTime]::UtcNow.AddSeconds(60)
        while ([DateTime]::UtcNow -lt $deadline -and -not $process.HasExited) {
            try {
                $response = Invoke-EShopHttp -Session $probeSession -Path '/api/info'
                $info = $response.Body | ConvertFrom-Json
                break
            }
            catch { Start-Sleep -Milliseconds 200 }
        }
        if (-not $info -or $process.HasExited) {
            throw 'The packaged application did not become ready on its local loopback endpoint.'
        }
        Assert-EShopPackageInfo -Info $info -ExpectedAppVersion $AppVersion `
            -ExpectedCommitSha $CommitSha -ExpectedPricingVersion $core.Version -ExpectedSlotRole $slotRole

        $basketSession = Start-EShopBasket -BaseUri $base -Sku 'ESH-001' -NoProxy
        $basket = Invoke-EShopHttp -Session $basketSession -Path '/Basket'
        $token = Get-EShopFormValue -Html $basket.Body -Name '__RequestVerificationToken'
        $promo = Invoke-EShopHttp -Session $basketSession -Path '/Basket/Promo' -Method POST `
            -ExpectedStatus @(302, 303) -Form @{ __RequestVerificationToken = $token; code = 'FREESHIP10' }
        if ($promo.Location -notmatch '^/Basket/?$') { throw 'The package-mode promo did not redirect to the basket.' }
        $basket = Invoke-EShopHttp -Session $basketSession -Path '/Basket'
        $quote = Assert-EShopBasketQuote -Html $basket.Body
        return [pscustomobject]@{
            status = 'passed'
            corePackageVersion = $CorePackageVersion
            corePackageFeed = $CorePackageFeed
            coreAssemblyVersion = $core.Version
            coreAssemblySha256 = $core.Sha256
            appVersion = $info.version
            commitSha = $info.gitSha
            pricing = $quote
        }
    }
    finally {
        if ($basketSession) { $basketSession.Client.Dispose() }
        if ($probeSession) { $probeSession.Client.Dispose() }
        try {
            if ($started -and -not $process.HasExited) {
                try { Stop-Process -Id $process.Id -ErrorAction Stop }
                catch { if (-not $process.HasExited) { throw } }
                if (-not $process.WaitForExit(5000)) { throw "Could not stop the package smoke process $($process.Id)." }
            }
            if ($output -and $output.IsCompleted) { Write-Verbose ($output.GetAwaiter().GetResult()) }
            if ($errors -and $errors.IsCompleted) { Write-Verbose ($errors.GetAwaiter().GetResult()) }
        }
        finally { $process.Dispose() }
    }
}
