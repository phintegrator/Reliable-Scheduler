"""Sample ReliableScheduler job: report a timestamp every time it runs.

The scheduler captures stdout in History, so this script needs no extra files or
third-party packages. Register it as an interval job with a three-minute interval.
"""

from datetime import datetime
import os
import socket


def main() -> None:
    now = datetime.now().astimezone().isoformat(timespec="seconds")
    print(f"Python heartbeat at {now}", flush=True)
    print(f"Host: {socket.gethostname()} | Process: {os.getpid()}", flush=True)
    print("Open this run in ReliableScheduler History to view this output.", flush=True)


if __name__ == "__main__":
    main()
