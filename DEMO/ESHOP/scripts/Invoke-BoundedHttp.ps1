#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [uri]$Uri,

    [ValidateSet('GET', 'POST')]
    [string]$Method = 'GET',

    [hashtable]$Headers = @{},

    [AllowEmptyString()]
    [string]$Body = '',

    [Parameter(Mandatory)]
    [ValidateRange(1, 120000)]
    [int]$TimeoutMilliseconds
)

$ErrorActionPreference = 'Stop'
$handler = [Net.Http.HttpClientHandler]::new()
$handler.AllowAutoRedirect = $false
$handler.UseCookies = $false
$client = [Net.Http.HttpClient]::new($handler)
$client.Timeout = [Threading.Timeout]::InfiniteTimeSpan
$client.MaxResponseContentBufferSize = 1048576
$request = [Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::new($Method), $Uri)
$cancellation = [Threading.CancellationTokenSource]::new()
$cancellation.CancelAfter($TimeoutMilliseconds)
$response = $null
try {
    foreach ($entry in $Headers.GetEnumerator()) {
        if (-not $request.Headers.TryAddWithoutValidation([string]$entry.Key, [string]$entry.Value)) {
            throw "Could not set HTTP header '$($entry.Key)'."
        }
    }
    if ($Method -eq 'POST') {
        $request.Content = [Net.Http.StringContent]::new($Body, [Text.Encoding]::UTF8, 'application/json')
    }
    $cancelled = [Threading.Tasks.Task]::Delay([Threading.Timeout]::Infinite, $cancellation.Token)
    $send = $client.SendAsync($request, [Net.Http.HttpCompletionOption]::ResponseContentRead, $cancellation.Token)
    $finished = [Threading.Tasks.Task]::WhenAny([Threading.Tasks.Task[]]@($send, $cancelled)).GetAwaiter().GetResult()
    if ($cancellation.IsCancellationRequested -or -not [object]::ReferenceEquals($finished, $send)) {
        throw "HTTP request timed out after $TimeoutMilliseconds ms."
    }
    $response = $send.GetAwaiter().GetResult()
    $read = $response.Content.ReadAsStringAsync()
    $finished = [Threading.Tasks.Task]::WhenAny([Threading.Tasks.Task[]]@($read, $cancelled)).GetAwaiter().GetResult()
    if ($cancellation.IsCancellationRequested -or -not [object]::ReferenceEquals($finished, $read)) {
        throw "HTTP response body timed out after $TimeoutMilliseconds ms."
    }
    [pscustomobject]@{ StatusCode = [int]$response.StatusCode; Body = $read.GetAwaiter().GetResult() }
}
catch {
    if ($cancellation.IsCancellationRequested) { throw "HTTP request timed out after $TimeoutMilliseconds ms." }
    throw
}
finally {
    if ($response) { $response.Dispose() }
    $request.Dispose()
    $client.Dispose()
    $handler.Dispose()
    $cancellation.Dispose()
}
