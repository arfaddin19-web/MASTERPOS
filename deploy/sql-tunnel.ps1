# Self-healing SQL tunnel: keeps localhost:1433 forwarded to the VPS's
# localhost-only MSSQL. Restarts itself after any drop (network blip,
# sleep, ssh death) so client tools never stay disconnected.
$key = Join-Path $env:USERPROFILE '.ssh\mposvps_ed25519'
while ($true) {
    ssh -i $key -N -L 1433:127.0.0.1:1433 -o BatchMode=yes -o ExitOnForwardFailure=yes -o ServerAliveInterval=30 -o ServerAliveCountMax=3 mposvm@163.47.151.148
    Start-Sleep -Seconds 5
}
