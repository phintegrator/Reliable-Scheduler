# Sends one JSON request to the ReliableScheduler pipe and prints the response.
# Usage: .\send-ipc.ps1 -Json '{"id":"1","command":"ping"}'
param(
    [Parameter(Mandatory)][string]$Json,
    [int]$TimeoutMs = 3000
)

$pipe = [System.IO.Pipes.NamedPipeClientStream]::new(".", "ReliableScheduler",
    [System.IO.Pipes.PipeDirection]::InOut, [System.IO.Pipes.PipeOptions]::Asynchronous)
try
{
    $pipe.Connect($TimeoutMs)
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($Json + "`n")
    $pipe.Write($bytes, 0, $bytes.Length)
    $pipe.Flush()
    $reader = [System.IO.StreamReader]::new($pipe)
    $reader.ReadLine()
}
finally
{
    $pipe.Dispose()
}
