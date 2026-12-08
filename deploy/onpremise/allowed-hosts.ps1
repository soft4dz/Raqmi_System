# deploy/onpremise/allowed-hosts.ps1
#
# Dot-sourced by install-server.ps1 and update-server.ps1 (P1-10). Computes
# the value of RAQMI_ALLOWEDHOSTS, the list of host names the API answers to
# (ASP.NET Core host filtering, "AllowedHosts"). A request whose Host header
# is not in the list is refused with "400 Bad Request - Invalid Hostname":
# this stops DNS-rebinding and Host-header tricks, and makes the API answer
# only under the names the hotel actually uses to reach it.
#
# appsettings.Production.json keeps "*" on purpose: an installation whose
# raqmi.env.ps1 has no RAQMI_ALLOWEDHOSTS line keeps working exactly as before.
#
# Automatic list: localhost, 127.0.0.1, [::1], the computer name, its full DNS
# name when the server is in a domain, and every IPv4 address of the server
# (link-local 169.254.x.x excluded). The workstations reach the API by one of
# these (RAQMI_DESKTOP_API_URL / ApiBaseUrl), unless the hotel uses a DNS alias:
# pass it as an extra name.

# Returns the automatic list, lower-case, without duplicates.
function Get-RaqmiDefaultAllowedHosts {
    $hosts = New-Object 'System.Collections.Generic.List[string]'

    $candidates = @('localhost', '127.0.0.1', '[::1]', $env:COMPUTERNAME)

    try {
        $ipProperties = [System.Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties()
        if (-not [string]::IsNullOrWhiteSpace($ipProperties.DomainName)) {
            $candidates += ('{0}.{1}' -f $ipProperties.HostName, $ipProperties.DomainName)
        }
    }
    catch {
        # No domain information: the computer name and the addresses remain.
    }

    try {
        $addresses = Get-NetIPAddress -AddressFamily IPv4 -ErrorAction Stop |
            Where-Object { $_.IPAddress -ne '127.0.0.1' -and $_.IPAddress -notlike '169.254.*' } |
            ForEach-Object { $_.IPAddress }
        $candidates += $addresses
    }
    catch {
        # Get-NetIPAddress unavailable: names only.
    }

    foreach ($candidate in $candidates) {
        if ([string]::IsNullOrWhiteSpace($candidate)) { continue }
        $value = $candidate.Trim().ToLowerInvariant()
        if (-not $hosts.Contains($value)) { $hosts.Add($value) }
    }

    return ,$hosts.ToArray()
}

# Turns the -AllowedHosts parameter of the scripts into the final value:
#   'auto' (or empty)  -> the automatic list;
#   '*'                -> no host filtering (the previous behaviour);
#   'a;b' or 'a,b'     -> the automatic list PLUS these names (a DNS alias,
#                         a public name...). Ports are not part of a host.
function Resolve-RaqmiAllowedHosts {
    param([AllowEmptyString()][string]$Requested)

    if ($null -eq $Requested) { $Requested = '' }
    $Requested = $Requested.Trim()

    if ($Requested -eq '*') {
        return '*'
    }

    $hosts = New-Object 'System.Collections.Generic.List[string]'
    foreach ($value in (Get-RaqmiDefaultAllowedHosts)) { $hosts.Add($value) }

    if ($Requested -ne '' -and $Requested -ne 'auto') {
        foreach ($extra in ($Requested -split '[;,]')) {
            $value = $extra.Trim().ToLowerInvariant()
            if ($value -eq '') { continue }
            if ($value -match '[\s/]' -or $value -match '^[a-z]+:') {
                throw "AllowedHosts: '$extra' is not a host name (no scheme, path or space; e.g. raqmi.hotel.local)."
            }
            if (-not $hosts.Contains($value)) { $hosts.Add($value) }
        }
    }

    return ($hosts.ToArray() -join ';')
}
