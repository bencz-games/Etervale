namespace PristonTale.Persistence.Abstractions;

// A repository method that only reads: a provider may run it beside the writes (SQLite runs it on its read threads, which
// a write waiting for the database's lock never holds). A method without it is taken for a write.
[AttributeUsage(AttributeTargets.Method)]
public sealed class DatabaseReadAttribute : Attribute;
