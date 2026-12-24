package org.libsdl.app;

public final class ManagedSessionTest {
    private static void check(boolean value, String message) {
        if (!value) throw new AssertionError(message);
    }

    public static void main(String[] args) {
        Object activity = new Object();
        Object duplicate = new Object();
        ManagedSession state = new ManagedSession();
        check(!state.attach("orphan", activity), "orphan activity must not initialize SDL");
        check(state.reserve("first") && !state.reserve("second"), "only one reservation");
        check(!state.attach("wrong", activity), "wrong token must not attach");
        check(state.attach("first", activity) && !state.attach("first", duplicate), "only one activity");
        check(!state.canStart("first", duplicate) && state.begin("first", activity), "only the owner can start");
        check(!state.begin("first", activity) && state.canPause(activity), "only one worker");
        check(!state.stop(duplicate) && state.stop(activity) && !state.stop(activity), "stop is idempotent and owner-only");
        check(!state.canPause(activity) && !state.release("first"), "stopping prevents new pauses but keeps the reservation");
        state.markDestroyed(duplicate);
        check(!state.destroyed(), "a duplicate cannot destroy the owner");
        state.markDestroyed(activity);
        check(state.destroyed() && state.running() && !state.release("first") && !state.reserve("next"),
            "destroyed activity must not release a live worker");
        check(!state.complete("wrong") && state.complete("first") && state.release("first"), "completion releases destroyed owner");
        check(state.reserve("next") && !state.complete("first"), "stale completion cannot affect a new session");
        check(state.attach("next", activity) && state.begin("next", activity), "new session after cleanup");
        check(state.complete("next") && !state.release("next"), "normal worker exit waits for activity destruction");
        state.markDestroyed(activity);
        check(state.release("next") && state.reserve("cancelled") && state.complete("cancelled") && state.release("cancelled"),
            "startup cancellation before activity creation");
        check(state.reserve("closed") && state.attach("closed", activity), "close during startup fixture");
        state.markDestroyed(activity);
        check(!state.begin("closed", activity) && state.release("closed"), "destroyed startup must not start a worker");
        System.out.println("PASS managed SDL session: reservation, duplicate/orphan rejection, stop, deferred cleanup, restart");
    }
}
