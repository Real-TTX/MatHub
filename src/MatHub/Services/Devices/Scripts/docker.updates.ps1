# which images have a newer version under the same name: the digest of the registry against the one that is here
$docker = Docker
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$accept = 'application/vnd.oci.image.index.v1+json,application/vnd.docker.distribution.manifest.list.v2+json,application/vnd.oci.image.manifest.v1+json,application/vnd.docker.distribution.manifest.v2+json'
function Digest([string]$server, [string]$repository, [string]$tag) {
    $url = "https://$server/v2/$repository/manifests/$tag"
    $bearer = $null
    foreach ($try in 1, 2) {
        $r = [Net.HttpWebRequest]::Create($url); $r.Method = 'HEAD'; $r.Timeout = 6000; $r.Accept = $accept
        if ($bearer) { $r.Headers['Authorization'] = "Bearer $bearer" }
        try { $a = $r.GetResponse(); $d = $a.Headers['Docker-Content-Digest']; $a.Close(); return $d }
        catch [Net.WebException] {
            $a = $_.Exception.Response
            if (-not $a -or [int]$a.StatusCode -ne 401 -or $bearer) { return $null }
            $ask = $a.Headers['WWW-Authenticate']; $a.Close()
            if ($ask -notmatch 'realm="(https://[^"]+)"') { return $null }
            $realm = $Matches[1]; $service = if ($ask -match 'service="([^"]+)"') { $Matches[1] } else { '' }
            $t = Invoke-RestMethod -UseBasicParsing -TimeoutSec 6 -Uri "$($realm)?service=$([Uri]::EscapeDataString($service))&scope=$([Uri]::EscapeDataString("repository:$($repository):pull"))"
            $bearer = if ($t.token) { $t.token } else { $t.access_token }
        }
    }
}
$until = (Get-Date).AddSeconds(45)
$newer = @()
foreach ($image in @(Run $docker @('ps', '-a', '--format', '{{.Image}}') | Sort-Object -Unique)) {
    if ((Get-Date) -gt $until) { break }
    if ($image -match '@|^sha256:' -or $image -notmatch '^[a-z0-9]') { continue }
    try {
        $here = @((Run $docker @('image', 'inspect', '--format', '{{json .RepoDigests}}', $image) | Select-Object -Last 1) | ConvertFrom-Json)
        if ($here.Count -eq 0) { continue }
        $name = $image; $tag = 'latest'
        if ($image -match '^(.+):([^:/]+)$') { $name = $Matches[1]; $tag = $Matches[2] }
        $first = $name.Split('/')[0]
        if ($name.Contains('/') -and ($first.Contains('.') -or $first.Contains(':'))) { $server = $first; $repository = $name.Substring($first.Length + 1) }
        else { $server = 'registry-1.docker.io'; $repository = $(if ($name.Contains('/')) { $name } else { "library/$name" }) }
        $there = Digest $server $repository $tag
        if ($there -and -not ($here | Where-Object { ([string]$_).EndsWith($there) })) { $newer += $image }
    } catch { }
}
$data = @{ images = @($newer) }
