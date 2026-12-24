# 030. Android waits for a submitted fence after a timeout

Part: runtime.

Some Android driver waits have returned `VK_TIMEOUT` even when an infinite wait was requested. A timeout does
not establish completion. The Android runtime waits in one-second slices on the same fence, with a 30-second
retry budget and a short sleep between immediate timeouts. Any other failure, or expiry of the budget, is fatal
through the existing completion check. Resources are never released on timeout. Desktop keeps the infinite wait.

## Verification

Run the transfer, compute, texture and resize repros on the rebuilt runtime. On Android, exercise repeated uploads,
field transitions and pause/resume; collect the `ETERVALE_VK` log and validation messages. No driver-specific
failure or recovery is claimed without the corresponding device log.
