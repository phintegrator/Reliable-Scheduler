# Sends one JSON request to the Rust client pipe and prints the response.
# Usage: .\send-ipc.ps1 -Json '{"id":"1","command":"ping"}'
param(
    [Parameter(Mandatory)][string]$Json,
    [int]$TimeoutMs = 3000,
    [string]$PipeName = 'ReliableSchedulerAgent'
)

$pipe = [System.IO.Pipes.NamedPipeClientStream]::new(".", $PipeName,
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
