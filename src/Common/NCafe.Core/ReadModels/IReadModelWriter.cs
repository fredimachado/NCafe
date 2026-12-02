namespace NCafe.Core.ReadModels;

// Writes read models a service keeps from integration messages, not from its own streams. It keeps no checkpoint,
// so the caller cannot rebuild a lost write: each method returns only after the write is fsynced to Redis's
// append-only file, and throws when that is not confirmed (the caller must not acknowledge its message then).
// A read-model type has one writer: its projection or this writer, never both (DependencyRegistration enforces it).
public interface IReadModelWriter<T> where T : ReadModel
{
    // Stores model only if no model with its id is stored; a stored one is left unchanged.
    Task AddIfAbsent(T model);

    // Stores model, replacing any stored model with its id.
    Task Put(T model);
}
