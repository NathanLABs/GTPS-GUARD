namespace GtpsGuard.Storage;

// pesannya sudah siap ditampilkan
internal sealed class RemoteStoreException(string message, Exception? inner = null) : Exception(message, inner);
