# GPU timestamp capabilities and elapsed intervals

## Symptom

GPU timing can be unavailable or incorrect when a queue lacks
timestamp support or its counter wraps.

## Cause

Timestamp support depends on the selected queue family.
Subtracting converted absolute timestamps does not account
for the counter's valid bit width.

## Change

Check timestampValidBits before creating a query pool.
Read elapsed query pairs without waiting and subtract raw
ticks modulo the counter width before converting to time.
The interval must be shorter than one full counter wrap.

The runtime interface is version 8. CPU profiling remains
available when GPU timestamps are unsupported.

## Test

Compile-time checks cover ordinary subtraction and 32-bit
and 64-bit counter wrap. GpuTimestampRepro records and
collects 16 independent timestamp pairs without waiting.
It exits with code 2 on unsupported hardware.
