#Requires -Version 7.0

function Get-EShopBaseUri {
    param([Parameter(Mandatory)][string] $BaseUrl)

    $uri = $null
    if (-not [Uri]::TryCreate($BaseUrl, [UriKind]::Absolute, [ref]$uri) -or
        $uri.Scheme -notin @('http', 'https') -or $uri.AbsolutePath -ne '/' -or
        $uri.Query -or $uri.Fragment -or $uri.UserInfo) {
        throw 'BaseUrl must be an absolute HTTP(S) origin without a path, query, credentials, or fragment.'
    }
    return $uri
}

function New-EShopHttpSession {
    param([Parameter(Mandatory)][Uri] $BaseUri, [switch] $NoProxy)

    $cookies = [Net.CookieContainer]::new()
    $handler = [Net.Http.HttpClientHandler]::new()
    $handler.CookieContainer = $cookies
    $handler.AllowAutoRedirect = $false
    if ($NoProxy) { $handler.UseProxy = $false }
    $client = [Net.Http.HttpClient]::new($handler, $true)
    $client.Timeout = [TimeSpan]::FromSeconds(30)
    return [pscustomobject]@{ BaseUri = $BaseUri; Cookies = $cookies; Client = $client }
}

function Invoke-EShopHttp {
    param(
        [Parameter(Mandatory)] $Session,
        [Parameter(Mandatory)][string] $Path,
        [ValidateSet('GET', 'POST')][string] $Method = 'GET',
        [hashtable] $Form,
        [string] $Json,
        [int[]] $ExpectedStatus = @(200)
    )

    if (-not $Path.StartsWith('/') -or $Path.StartsWith('//')) {
        throw 'HTTP paths must be relative to the selected eShop origin.'
    }
    $uri = [Uri]::new($Session.BaseUri, $Path)
    if ($uri.Host -ne $Session.BaseUri.Host -or $uri.Port -ne $Session.BaseUri.Port -or
        $uri.Scheme -ne $Session.BaseUri.Scheme) {
        throw 'HTTP request would leave the selected eShop origin.'
    }
    $request = [Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::new($Method), $uri)
    if ($null -ne $Form) {
        $pairs = [Collections.Generic.List[Collections.Generic.KeyValuePair[string,string]]]::new()
        foreach ($key in $Form.Keys) {
            $pairs.Add([Collections.Generic.KeyValuePair[string,string]]::new([string]$key, [string]$Form[$key]))
        }
        $request.Content = [Net.Http.FormUrlEncodedContent]::new($pairs)
    }
    elseif ($Json) {
        $request.Content = [Net.Http.StringContent]::new($Json, [Text.Encoding]::UTF8, 'application/json')
    }
    try {
        $response = $Session.Client.SendAsync($request).GetAwaiter().GetResult()
        try {
            $status = [int]$response.StatusCode
            $body = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
            $location = if ($response.Headers.Location) { $response.Headers.Location.OriginalString } else { '' }
            if ($status -notin $ExpectedStatus) {
                throw "$Method $Path returned HTTP $status; expected $($ExpectedStatus -join ', ')."
            }
            return [pscustomobject]@{ Status = $status; Body = $body; Location = $location }
        }
        finally { $response.Dispose() }
    }
    finally { $request.Dispose() }
}

function Get-EShopFormValue {
    param([Parameter(Mandatory)][string] $Html, [Parameter(Mandatory)][string] $Name)

    foreach ($tag in [regex]::Matches($Html, '<input\b[^>]*>', 'IgnoreCase')) {
        $attributes = @{}
        foreach ($attribute in [regex]::Matches($tag.Value, '(?<key>[a-z_:][-a-z0-9_:.]*)\s*=\s*(?:"(?<double>[^"]*)"|''(?<single>[^'']*)'')', 'IgnoreCase')) {
            $value = if ($attribute.Groups['double'].Success) {
                $attribute.Groups['double'].Value
            } else {
                $attribute.Groups['single'].Value
            }
            $attributes[$attribute.Groups['key'].Value] = [Net.WebUtility]::HtmlDecode($value)
        }
        if ($attributes['name'] -eq $Name -and -not [string]::IsNullOrWhiteSpace($attributes['value'])) {
            return $attributes['value']
        }
    }
    throw "The eShop form did not contain a nonempty '$Name' field."
}

function Get-EShopCatalogSku {
    param([Parameter(Mandatory)] $Session, [string] $Sku)

    if (-not [string]::IsNullOrWhiteSpace($Sku)) { return $Sku.Trim() }
    $response = Invoke-EShopHttp -Session $Session -Path '/api/catalog?pageSize=100'
    $products = @($response.Body | ConvertFrom-Json)
    $product = $products | Where-Object { $_.sku -and $_.stockOnHand -gt 0 } | Select-Object -First 1
    if (-not $product) { throw 'The catalog did not return an in-stock product; provide a valid -Sku.' }
    return [string]$product.sku
}

function Start-EShopBasket {
    param([Parameter(Mandatory)][Uri] $BaseUri, [Parameter(Mandatory)][string] $Sku, [switch] $NoProxy)

    $session = New-EShopHttpSession -BaseUri $BaseUri -NoProxy:$NoProxy
    try {
        $encodedSku = [Uri]::EscapeDataString($Sku)
        $details = Invoke-EShopHttp -Session $session -Path "/Catalog/Details/$encodedSku"
        $token = Get-EShopFormValue -Html $details.Body -Name '__RequestVerificationToken'
        $add = Invoke-EShopHttp -Session $session -Path '/Basket/Add' -Method POST -ExpectedStatus @(302, 303) `
            -Form @{ __RequestVerificationToken = $token; sku = $Sku; quantity = '1' }
        if ($add.Location -ne '/Basket') {
            throw "POST /Basket/Add did not redirect to /Basket."
        }
        $session | Add-Member -NotePropertyName Sku -NotePropertyValue $Sku
        $session | Add-Member -NotePropertyName EncodedSku -NotePropertyValue $encodedSku
        $session | Add-Member -NotePropertyName Token -NotePropertyValue $token
        return $session
    }
    catch {
        $session.Client.Dispose()
        throw
    }
}

function Add-EShopDemoReview {
    param([Parameter(Mandatory)] $Session)

    $path = "/Catalog/Details/$($Session.EncodedSku)/Review"
    $response = Invoke-EShopHttp -Session $Session -Path $path -Method POST -ExpectedStatus @(302, 303) -Form @{
        __RequestVerificationToken = $Session.Token
        ReviewerName = 'Demo Shopper'
        Rating = '5'
        Title = 'Classroom demo review'
        Body = 'Fictional review generated by the classroom demo.'
    }
    if (-not $response.Location.StartsWith("/Catalog/Details/$($Session.EncodedSku)", [StringComparison]::OrdinalIgnoreCase)) {
        throw "POST $path did not redirect to the product details."
    }
}

function Start-EShopCheckout {
    param([Parameter(Mandatory)] $Session)

    $response = Invoke-EShopHttp -Session $Session -Path '/Checkout'
    $variant = [regex]::Match($response.Body, 'data-checkout-variant\s*=\s*["''](VariantA|VariantB)["'']', 'IgnoreCase')
    $preview = [regex]::Match($response.Body, 'data-preview\s*=\s*["''](true|false)["'']', 'IgnoreCase')
    if (-not $variant.Success -or -not $preview.Success -or $preview.Groups[1].Value -ine 'false') {
        throw 'Checkout did not return a non-preview VariantA or VariantB form.'
    }
    $cookie = $Session.Cookies.GetCookies($Session.BaseUri)['eshop_visitor']
    if (-not $cookie -or [string]::IsNullOrWhiteSpace($cookie.Value)) {
        throw 'Checkout did not establish an eShop visitor cookie.'
    }
    return [pscustomobject]@{
        Variant = $variant.Groups[1].Value
        VisitorCookie = $cookie.Value
        Ticket = Get-EShopFormValue -Html $response.Body -Name 'ticket'
        Token = Get-EShopFormValue -Html $response.Body -Name '__RequestVerificationToken'
    }
}

function Complete-EShopCheckout {
    param([Parameter(Mandatory)] $Session, [Parameter(Mandatory)] $Checkout)

    $shipping = @{
        Name = 'Demo Shopper'; Email = 'demo@example.invalid'; Phone = '555-0100'
        Line1 = '1 Example Street'; City = 'Example'; State = 'WA'
        PostalCode = '98000'; Country = 'US'
        __RequestVerificationToken = $Checkout.Token; ticket = $Checkout.Ticket
    }
    if ($Checkout.Variant -ieq 'VariantA') {
        $review = Invoke-EShopHttp -Session $Session -Path '/Checkout/Review' -Method POST -Form $shipping
        $shipping = @{
            __RequestVerificationToken = Get-EShopFormValue -Html $review.Body -Name '__RequestVerificationToken'
            ticket = Get-EShopFormValue -Html $review.Body -Name 'ticket'
        }
    }
    $placed = Invoke-EShopHttp -Session $Session -Path '/Checkout/Place' -Method POST `
        -ExpectedStatus @(302, 303) -Form $shipping
    if ($placed.Location -notmatch '^/Orders/[^/?#]+(?:\?.*)?$') {
        throw 'POST /Checkout/Place did not redirect to a created order.'
    }
}
