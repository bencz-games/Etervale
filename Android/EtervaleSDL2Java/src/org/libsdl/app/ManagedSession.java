package org.libsdl.app;

// Accessed only by the Android UI thread. A token survives activity destruction until the managed worker has stopped.
final class ManagedSession {
    private String token;
    private Object owner;
    private boolean running;
    private boolean destroyed;
    private boolean stopping;

    boolean reserve(String value) {
        if (token != null || value == null || value.isEmpty()) return false;
        token = value;
        return true;
    }

    boolean matches(String value) { return token != null && token.equals(value); }
    boolean owns(Object activity) { return owner != null && owner == activity; }
    Object owner() { return owner; }
    boolean running() { return running; }
    boolean destroyed() { return destroyed; }

    boolean attach(String value, Object activity) {
        if (!matches(value) || owner != null || activity == null) return false;
        owner = activity;
        return true;
    }

    boolean canStart(String value, Object activity) {
        return matches(value) && owns(activity) && !running && !destroyed && !stopping;
    }

    boolean begin(String value, Object activity) {
        if (!canStart(value, activity)) return false;
        running = true;
        return true;
    }

    boolean canPause(Object activity) { return owns(activity) && running && !stopping && !destroyed; }

    boolean stop(Object activity) {
        if (!owns(activity) || !running || stopping) return false;
        stopping = true;
        return true;
    }

    void markDestroyed(Object activity) {
        if (owns(activity)) destroyed = true;
    }

    boolean complete(String value) {
        if (!matches(value)) return false;
        running = false;
        stopping = true;
        return true;
    }

    boolean release(String value) {
        if (!matches(value) || running || (owner != null && !destroyed)) return false;
        token = null;
        owner = null;
        destroyed = false;
        stopping = false;
        return true;
    }
}
