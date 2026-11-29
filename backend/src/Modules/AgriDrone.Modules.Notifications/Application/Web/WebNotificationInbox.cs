using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using AgriDrone.SharedKernel.Application;

namespace AgriDrone.Modules.Notifications.Application.Web;

public sealed class WebNotificationInbox(IWebNotificationStore store, TimeProvider timeProvider)
{
    private const int CursorSize = sizeof(long) + 16;
    private const int EncodedCursorSize = 32;

    public async Task<Result<WebNotificationPage>> ListAsync(
        WebNotificationScope scope, int pageSize, bool unreadOnly, string? cursor,
        CancellationToken cancellationToken)
    {
        if (pageSize is < 1 or > 100)
        {
            return Result.Failure<WebNotificationPage>(AppError.Failure(
                "Notifications.InvalidPageSize", "Page size must be between 1 and 100."));
        }

        WebNotificationPosition? after = null;
        if (cursor is not null)
        {
            if (!TryDecodeCursor(cursor, out var position))
            {
                return Result.Failure<WebNotificationPage>(AppError.Failure(
                    "Notifications.InvalidCursor", "The notification cursor is invalid."));
            }

            after = position;
        }

        var items = await store.ListAsync(scope, pageSize + 1, unreadOnly, after, cancellationToken);
        string? nextCursor = null;
        if (items.Count > pageSize)
        {
            items.RemoveAt(pageSize);
            var last = items[^1];
            nextCursor = EncodeCursor(new WebNotificationPosition(last.CreatedAt, last.Id));
        }

        return Result.Success(new WebNotificationPage(items, nextCursor));
    }

    public Task<int> CountUnreadAsync(WebNotificationScope scope, CancellationToken cancellationToken) =>
        store.CountUnreadAsync(scope, cancellationToken);

    public async Task<Result> MarkReadAsync(WebNotificationScope scope, Guid id, CancellationToken cancellationToken) =>
        await store.MarkReadAsync(scope, id, timeProvider.GetUtcNow(), cancellationToken)
            ? Result.Success()
            : Result.Failure(AppError.NotFound("Notifications.NotFound", "The notification was not found."));

    public Task MarkAllReadAsync(WebNotificationScope scope, CancellationToken cancellationToken) =>
        store.MarkAllReadAsync(scope, timeProvider.GetUtcNow(), cancellationToken);

    private static string EncodeCursor(WebNotificationPosition position)
    {
        Span<byte> bytes = stackalloc byte[CursorSize];
        BinaryPrimitives.WriteInt64BigEndian(bytes, position.CreatedAt.UtcTicks);
        position.Id.TryWriteBytes(bytes[sizeof(long)..]);
        return Base64Url.EncodeToString(bytes);
    }

    private static bool TryDecodeCursor(string cursor, out WebNotificationPosition position)
    {
        position = default;
        Span<byte> bytes = stackalloc byte[CursorSize];
        if (cursor.Length != EncodedCursorSize ||
            Base64Url.DecodeFromChars(cursor, bytes, out _, out var written) != OperationStatus.Done ||
            written != CursorSize)
        {
            return false;
        }

        var ticks = BinaryPrimitives.ReadInt64BigEndian(bytes);
        var id = new Guid(bytes[sizeof(long)..]);
        if ((ulong)ticks > (ulong)DateTimeOffset.MaxValue.UtcTicks || id == Guid.Empty)
        {
            return false;
        }

        position = new WebNotificationPosition(new DateTimeOffset(ticks, TimeSpan.Zero), id);
        return true;
    }
}

public sealed record WebNotificationPage(IReadOnlyList<WebNotificationItem> Items, string? NextCursor);
