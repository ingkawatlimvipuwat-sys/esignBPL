using BplDocs.Infrastructure.Storage;
using Shouldly;

namespace BplDocs.Integration.Tests.Storage;

public class LocalFileStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bpldocs-store-" + Guid.NewGuid().ToString("N"));
    private LocalFileStore Store => new(_root);

    [Fact]
    public async Task Writes_and_reads_back_with_checksum()
    {
        var ct = TestContext.Current.CancellationToken;
        var key = StorageKeys.Final(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), ".pdf");
        var result = await Store.WriteNewAsync(key, new MemoryStream("hello"u8.ToArray()), ct);
        result.SizeBytes.ShouldBe(5);
        result.Sha256.ShouldBe("2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824");
        await using var read = await Store.OpenReadAsync(key, ct);
        new StreamReader(read).ReadToEnd().ShouldBe("hello");
    }

    [Fact]
    public async Task Refuses_to_overwrite_existing_key()
    {
        var ct = TestContext.Current.CancellationToken;
        var key = StorageKeys.Quarantine(Guid.NewGuid());
        await Store.WriteNewAsync(key, new MemoryStream([1]), ct);
        await Should.ThrowAsync<IOException>(() => Store.WriteNewAsync(key, new MemoryStream([2]), ct));
        await using var read = await Store.OpenReadAsync(key, ct);
        read.ReadByte().ShouldBe(1);
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("/etc/passwd")]
    [InlineData("documents/../../x")]
    [InlineData("documents\\x")]
    public async Task Rejects_unsafe_keys(string key) =>
        await Should.ThrowAsync<ArgumentException>(() => Store.WriteNewAsync(key, new MemoryStream([1]), TestContext.Current.CancellationToken));

    [Fact]
    public async Task No_partial_file_visible_when_stream_fails()
    {
        var ct = TestContext.Current.CancellationToken;
        var key = StorageKeys.Quarantine(Guid.NewGuid());
        await Should.ThrowAsync<InvalidOperationException>(() => Store.WriteNewAsync(key, new FailingStream(), ct));
        (await Store.ExistsAsync(key, ct)).ShouldBeFalse();
        Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories).ShouldBeEmpty();   // no temp file left behind
    }

    [Fact]
    public async Task List_returns_committed_objects_only_never_temp_files()
    {
        var ct = TestContext.Current.CancellationToken;
        var a = StorageKeys.Quarantine(Guid.NewGuid());
        var b = StorageKeys.Quarantine(Guid.NewGuid());
        await Store.WriteNewAsync(a, new MemoryStream([1]), ct);
        await Store.WriteNewAsync(b, new MemoryStream([2]), ct);
        // simulate an in-flight temp file from a concurrent writer
        File.WriteAllBytes(Path.Combine(_root, a + ".tmp-deadbeef"), [9]);
        var listed = new List<string>();
        await foreach (var k in Store.ListAsync("quarantine/", ct)) listed.Add(k);
        listed.ShouldBe([a, b], ignoreOrder: true);
        (await ListAll("documents/")).ShouldBeEmpty();
    }

    [Fact]
    public async Task Last_modified_is_reported_for_existing_and_null_for_missing()
    {
        var ct = TestContext.Current.CancellationToken;
        var key = StorageKeys.Quarantine(Guid.NewGuid());
        (await Store.GetLastModifiedAsync(key, ct)).ShouldBeNull();
        await Store.WriteNewAsync(key, new MemoryStream([1]), ct);
        var modified = await Store.GetLastModifiedAsync(key, ct);
        modified.ShouldNotBeNull();
        (DateTimeOffset.UtcNow - modified.Value).ShouldBeLessThan(TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task Only_quarantine_objects_can_be_deleted()
    {
        var ct = TestContext.Current.CancellationToken;
        var key = StorageKeys.Final(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), ".pdf");
        await Store.WriteNewAsync(key, new MemoryStream([1]), ct);
        await Should.ThrowAsync<InvalidOperationException>(() => Store.DeleteQuarantineAsync(key, ct));
        (await Store.ExistsAsync(key, ct)).ShouldBeTrue();
    }

    private async Task<List<string>> ListAll(string prefix)
    {
        var l = new List<string>();
        await foreach (var k in Store.ListAsync(prefix, TestContext.Current.CancellationToken)) l.Add(k);
        return l;
    }

    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

    private sealed class FailingStream : MemoryStream
    {
        private int _reads;
        public FailingStream() : base(new byte[100_000]) { }
        public override int Read(byte[] buffer, int offset, int count) => ++_reads > 1 ? throw new InvalidOperationException("boom") : base.Read(buffer, offset, Math.Min(count, 10));
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => ++_reads > 1 ? throw new InvalidOperationException("boom") : base.ReadAsync(buffer[..Math.Min(buffer.Length, 10)], ct);
    }
}
