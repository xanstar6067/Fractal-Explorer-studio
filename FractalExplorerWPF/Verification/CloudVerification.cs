using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FractalExplorerWPF.Infrastructure;
using FractalExplorerWPF.Infrastructure.Cloud;
using FractalExplorerWPF.Models;
using FractalExplorerWPF.Views;

internal static partial class Program
{
    private static async Task VerifyCloudAsync()
    {
        using var sandbox = DataSandbox.Create("cloud");
        var vault = new MemoryCloudVault { Value = new() { Email = "test@example.invalid", RefreshToken = "initial" } };
        var server = new FakeCloudServer();
        using var client = new FractalCloudClient(new HttpClient(server) { BaseAddress = new("https://cloud.invalid") }, vault);
        await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => client.ListAsync(default)));
        Check(server.Refreshes == 1 && server.MaxRefreshesInFlight == 1, "Concurrent calls must share one refresh.");
        Check(vault.Value?.RefreshToken == "refresh-1", "Rotated refresh token must be persisted.");
        server.UnauthorizedResponses = 1;
        await client.ListAsync(default);
        Check(server.Refreshes == 2, "401 must refresh and retry once.");
        server.UnauthorizedResponses = 2;
        await ExpectCloudAsync<CloudLoginRequiredException>(() => client.ListAsync(default));
        Check(server.Refreshes == 3 && vault.Value is null, "Repeated 401 must stop and erase tokens.");
        await client.LoginAsync("test@example.invalid", "test-password", default);
        Check(server.LastLoginHasPassword && vault.Value?.RefreshToken == "login-refresh", "Login contract and vault.");
        server.FailRefresh = true;
        server.UnauthorizedResponses = 1;
        await ExpectCloudAsync<CloudLoginRequiredException>(() => client.ListAsync(default));
        Check(vault.Value is null, "Failed refresh must clear persistent credentials.");
        server.FailRefresh = false;
        await VerifyRefreshRecoveryAsync();
        server.LoginLifetime = 1;
        await client.LoginAsync("test@example.invalid", "test-password", default);
        int beforeExpiry = server.Refreshes;
        await Task.Delay(1050);
        await client.ListAsync(default);
        Check(server.Refreshes == beforeExpiry + 1, "expiresIn must be checked before sending saves request.");
        server.LoginLifetime = 3600;
        foreach (HttpStatusCode status in new[] { HttpStatusCode.BadRequest, HttpStatusCode.NotFound, HttpStatusCode.RequestEntityTooLarge })
        {
            server.ForcedStatus = status;
            try { await client.ListAsync(default); throw new InvalidOperationException("HTTP error was swallowed."); }
            catch (CloudApiException error) { Check(error.Status == status, "HTTP status must be preserved without response bodies."); }
        }

        FractalCloudClient.ValidateSave(new string('a', 100), "{\"x\":1}");
        await ExpectCloudAsync<InvalidOperationException>(() => client.CreateAsync(new string('a', 101), "{}", default));
        await ExpectCloudAsync<InvalidOperationException>(() => client.CreateAsync("big", "{\"x\":\"" + new string('я', 524288) + "\"}", default));
        await ExpectCloudAsync<JsonException>(() => client.CreateAsync("bad", "not-json", default));

        // Listing has no cloud size limit: even files above the former 8 MiB read guard stay visible.
        using (var sizeSandbox = DataSandbox.Create("cloud-large-local"))
        {
            var sizeServer = new FakeCloudServer();
            using var sizeClient = new FractalCloudClient(new HttpClient(sizeServer) { BaseAddress = new("https://cloud.invalid") },
                new MemoryCloudVault());
            await sizeClient.LoginAsync("size@example.invalid", "test-password", default);
            string directory = AppPaths.GetSavesDirectory("Fractal3DGrayScott");
            Directory.CreateDirectory(directory);
            foreach ((string name, int length) in new[] { ("Small", 32), ("Large", 2 * 1024 * 1024), ("Very large", 9 * 1024 * 1024) })
                File.WriteAllText(Path.Combine(directory, name + ".json"),
                    new JsonObject { ["SaveName"] = name, ["Data"] = new string('a', length) }.ToJsonString());
            var sizeSync = new CloudSyncService(sizeClient, new CloudSyncIndex(sizeClient.Server, sizeClient.Email!),
                new CloudRemoteCache(sizeClient.Server, sizeClient.Email!));
            CloudSnapshot sizes = await sizeSync.LoadAsync(null, default);
            Check(sizes.Entries.Count == 3 && sizes.UnreadableLocal == 0, "Large valid saves must stay visible, not unreadable.");
            Check(sizes.Entries.Count(e => e.UploadBlocked) == 2 && sizes.Entries.Count(e => e.CanUpload) == 1,
                "Only saves within the payload limit can be uploaded.");
            Check(sizes.Entries.Where(e => e.UploadBlocked).All(e => e.SizeWarning!.Contains("1 МиБ") && e.UploadProblem!.Contains("Отправка недоступна")),
                "Each oversized row must explain its size and cloud limit.");
            CloudCollisionDecision NoCollision(CloudCollision _) => throw new InvalidOperationException("Unexpected size collision.");
            CloudTransferReport sizeReport = await sizeSync.TransferAsync(sizes.Entries, CloudTransferMode.Sync, false, NoCollision, null, default);
            Check(sizeReport.Uploaded == 1 && sizeReport.TooLarge == 2 && sizeReport.Failures.Count == 0 && sizeServer.Creates == 1,
                "Mixed synchronization must upload the small save and skip oversized saves without requests or read errors.");
            sizeReport = await sizeSync.TransferAsync(sizes.Entries.Where(e => e.UploadBlocked).ToList(), CloudTransferMode.Upload,
                true, NoCollision, null, default);
            Check(sizeReport.TooLarge == 2 && sizeServer.Creates == 1, "Explicit selection must not bypass the size limit.");
            LocalCloudSave boundary = new("unused", "Mandelbrot", "Boundary", new string('a', FractalCloudClient.MaxJsonBytes), "unused");
            Check(!boundary.TooLarge && new LocalCloudSave("unused", "Mandelbrot", "Boundary", boundary.JsonData + "a", "unused").TooLarge,
                "The size boundary is exactly 1 MiB of UTF-8 payload, inclusive.");
        }

        var store = new FractalSaveStore<CloudTestState>("Mandelbrot", s => s.SaveName);
        SaveSlot<CloudTestState> slot = store.Save(new("Test", 10));
        File.WriteAllText(slot.PreviewPath, "LOCAL PREVIEW MUST NOT BE SENT");
        LocalCloudSave local = CloudSaveRepository.ReadLocal(slot.FilePath);
        Check(!local.JsonData.Contains("PREVIEW") && !local.JsonData.Contains("FilePath"), "Payload must not contain preview or disk path.");
        var index = new CloudSyncIndex(client.Server, client.Email!);
        var sync = new CloudSyncService(client, index, new CloudRemoteCache(client.Server, client.Email!));
        var decisions = new Queue<CloudCollisionDecision>();
        var asked = new List<CloudCollision>();
        CloudCollisionDecision Resolve(CloudCollision collision)
        {
            asked.Add(collision);
            if (collision.Kind is not CloudCollisionKind.CloudDeleted && collision.Remote?.JsonData is null)
                throw new InvalidOperationException("TEST: a collision must carry current remote data.");
            return decisions.Count > 0 ? decisions.Dequeue() : throw new InvalidOperationException("TEST: unexpected collision " + collision.Kind);
        }
        async Task<CloudSnapshot> LoadAsync(CloudSyncService service) => await service.LoadAsync(null, default);
        static CloudSyncEntry Entry(CloudSnapshot snapshot, string name) => snapshot.Entries.Single(e => e.Name == name);
        async Task<CloudTransferReport> TransferAsync(CloudSyncService service, IEnumerable<CloudSyncEntry> entries, CloudTransferMode mode,
            bool explicitSelection = false)
        {
            CloudTransferReport report = await service.TransferAsync(entries.ToList(), mode, explicitSelection, Resolve, null, default);
            Check(report.Failures.Count == 0, "Transfer failures: " + string.Join(" | ", report.Failures));
            return report;
        }

        CloudSnapshot snapshot = await LoadAsync(sync);
        Check(Entry(snapshot, "Test").State == CloudEntryState.LocalOnly, "A new save is shown as local only.");
        CloudTransferReport result = await TransferAsync(sync, snapshot.Entries, CloudTransferMode.Upload);
        Check(result.Uploaded == 1 && server.Saves.Count == 1 && index.Links.Single().Revision == 1 && server.JsonDataWasString,
            "Upload all must create the save, upload JSON as a string and retain revision.");
        Guid id = index.Links.Single().Id;
        Check(Entry(await LoadAsync(sync), "Test").State == CloudEntryState.Synced, "An uploaded save is shown as synchronized.");
        store.Save(new("Test", 20), slot);
        snapshot = await LoadAsync(sync);
        Check(Entry(snapshot, "Test").State == CloudEntryState.LocalChanged, "Local edit is detected.");
        await TransferAsync(sync, snapshot.Entries, CloudTransferMode.Upload);
        Check(server.Saves[id].Revision == 2, "Local edit must PUT its known revision.");
        server.Edit(id, 30);
        snapshot = await LoadAsync(sync);
        Check(Entry(snapshot, "Test").State == CloudEntryState.CloudChanged, "Cloud edit is detected.");
        result = await TransferAsync(sync, snapshot.Entries, CloudTransferMode.Upload);
        Check(result.NewerElsewhere == 1 && server.Iterations(id) == 30 && asked.Count == 0,
            "Upload all never overwrites a newer cloud version and does not ask about it.");
        decisions.Enqueue(new(CloudCollisionAction.Skip));
        result = await TransferAsync(sync, [Entry(snapshot, "Test")], CloudTransferMode.Upload, explicitSelection: true);
        Check(result.Skipped == 1 && asked.Single().Kind == CloudCollisionKind.CloudNewer && server.Iterations(id) == 30,
            "Explicit upload of an outdated save asks first.");
        await TransferAsync(sync, snapshot.Entries, CloudTransferMode.Download);
        Check(store.Load().Single().Iterations == 30 && !File.Exists(slot.PreviewPath), "Download all imports a cloud edit and invalidates preview.");

        store.Save(new("Test", 40), slot);
        server.Edit(id, 50);
        snapshot = await LoadAsync(sync);
        Check(Entry(snapshot, "Test").State == CloudEntryState.BothChanged, "Edits on both sides are a conflict.");
        asked.Clear();
        decisions.Enqueue(new(CloudCollisionAction.CancelAll));
        result = await TransferAsync(sync, snapshot.Entries, CloudTransferMode.Upload);
        Check(result.Cancelled && store.Load().Single().Iterations == 40 && server.Iterations(id) == 50 && asked.Count == 1,
            "Stopping at a conflict must retain both versions.");
        decisions.Enqueue(new(CloudCollisionAction.KeepBoth, "PC1 · "));
        await TransferAsync(sync, snapshot.Entries, CloudTransferMode.Sync);
        Check(store.Load().Select(s => (s.SaveName, s.Iterations)).Order().SequenceEqual(new[] { ("PC1 · Test", 40), ("Test", 50) }),
            "Keep both renames the local version and brings the cloud version under the original name.");
        Check(server.Saves.Values.Select(s => (s.Name, server.Iterations(s.Id))).Order().SequenceEqual(new[] { ("PC1 · Test", 40), ("Test", 50) }),
            "Keep both in sync mode uploads the renamed local version and leaves the cloud record intact.");
        slot = store.LoadSlots().Slots.Single(s => s.State.SaveName == "Test");
        Check((await LoadAsync(sync)).Entries.All(e => e.State == CloudEntryState.Synced), "After keep both every save is synchronized.");

        store.Save(new("Test", 60), slot);
        server.RaceNextPut = true;
        asked.Clear();
        decisions.Enqueue(new(CloudCollisionAction.UseLocal, ApplyToAll: true));
        await TransferAsync(sync, (await LoadAsync(sync)).Entries, CloudTransferMode.Upload);
        Check(server.Iterations(id) == 60 && asked.Single().Kind == CloudCollisionKind.BothChanged,
            "A racing PUT 409 must fetch and ask before retry.");

        int creates = server.Creates;
        await TransferAsync(sync, (await LoadAsync(sync)).Entries, CloudTransferMode.Sync);
        Check(server.Creates == creates, "Repeated sync must not duplicate saves.");

        // A second computer has its own files and index, but accesses the same server account.
        using (var secondPc = DataSandbox.Create("cloud-pc2"))
        {
            var secondSync = new CloudSyncService(client, new CloudSyncIndex(client.Server, client.Email!),
                new CloudRemoteCache(client.Server, client.Email!));
            var secondStore = new FractalSaveStore<CloudTestState>("Mandelbrot", s => s.SaveName);
            snapshot = await LoadAsync(secondSync);
            Check(snapshot.Entries.Count == 2 && snapshot.Entries.All(e => e.State == CloudEntryState.CloudOnly && e.Category == "Mandelbrot"),
                "A new PC sees cloud saves with their mode.");
            await TransferAsync(secondSync, snapshot.Entries, CloudTransferMode.Download);
            Check(secondStore.Load().Count == 2 && !Directory.GetFiles(secondStore.DirectoryPath, "*.png").Any(), "New PC downloads all saves, without previews.");
            SaveSlot<CloudTestState> secondSlot = secondStore.LoadSlots().Slots.Single(s => s.State.SaveName == "Test");
            secondStore.Save(new("Test", 75), secondSlot);
            foreach ((string name, int iterations) in new[] { ("Spiral", 2), ("Galaxy", 2), ("Twin", 5), ("A1", 2), ("A2", 2) })
                secondStore.Save(new(name, iterations));
            result = await TransferAsync(secondSync, (await LoadAsync(secondSync)).Entries, CloudTransferMode.Upload);
            Check(result.Uploaded == 6 && server.Iterations(id) == 75, "Second PC updates the same cloud id and uploads new saves.");
        }
        sandbox.InstallRecycleBin();

        SaveSlot<CloudTestState> spiral = store.Save(new("Spiral", 1));
        File.WriteAllText(spiral.PreviewPath, "SPIRAL PREVIEW");
        foreach ((string name, int iterations) in new[] { ("Galaxy", 1), ("Twin", 5), ("A1", 1), ("A2", 1) })
            store.Save(new(name, iterations));
        snapshot = await LoadAsync(sync);
        Check(Entry(snapshot, "Test").State == CloudEntryState.CloudChanged && Entry(snapshot, "Twin").State == CloudEntryState.Synced &&
              new[] { "Spiral", "Galaxy", "A1", "A2" }.All(name => Entry(snapshot, name).State == CloudEntryState.SameName),
            "Same names with different parameters are shown as already in the cloud; identical saves are linked silently.");

        asked.Clear();
        decisions.Enqueue(new(CloudCollisionAction.KeepBoth, "PC1 · "));
        await TransferAsync(sync, [Entry(snapshot, "Spiral")], CloudTransferMode.Upload, explicitSelection: true);
        SaveSlot<CloudTestState> renamedSpiral = store.LoadSlots().Slots.Single(s => s.State.SaveName.Contains("Spiral"));
        Check(renamedSpiral.State.SaveName == "PC1 · Spiral" && File.ReadAllText(renamedSpiral.PreviewPath) == "SPIRAL PREVIEW",
            "Keep both on upload renames the local file and moves its preview with it.");
        Check(server.Saves.Values.Count(s => s.Name.EndsWith("Spiral")) == 2 && asked.Single().Kind == CloudCollisionKind.SameName,
            "Keep both on upload creates a new cloud record next to the existing one.");

        SaveSlot<CloudTestState> galaxy = store.LoadSlots().Slots.Single(s => s.State.SaveName == "Galaxy");
        File.WriteAllText(galaxy.PreviewPath, "GALAXY PREVIEW");
        using (File.Open(galaxy.PreviewPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            decisions.Enqueue(new(CloudCollisionAction.UseCloud));
            result = await sync.TransferAsync([Entry(snapshot, "Galaxy")], CloudTransferMode.Download,
                true, Resolve, null, default);
            Check(result.Downloaded == 0 && result.Failures.Single().Contains(galaxy.PreviewPath) &&
                  store.Load().Single(s => s.SaveName == "Galaxy") == galaxy.State,
                "A cloud replacement must preserve the local state when its preview is locked.");
            result = await sync.DeleteLocalAsync([Entry(snapshot, "Galaxy")], null, default);
            Check(result.Deleted == 0 && result.Failures.Single().Contains(galaxy.PreviewPath) &&
                  File.Exists(galaxy.FilePath) && File.ReadAllText(galaxy.PreviewPath) == "GALAXY PREVIEW",
                "A local delete from the cloud manager must preserve both files when the preview is locked.");
        }

        int recycled = sandbox.Recycled.Count;
        decisions.Enqueue(new(CloudCollisionAction.UseCloud));
        await TransferAsync(sync, [Entry(snapshot, "Galaxy")], CloudTransferMode.Download, explicitSelection: true);
        Check(store.Load().Single(s => s.SaveName == "Galaxy").Iterations == 2 &&
              !File.Exists(galaxy.PreviewPath) && sandbox.Recycled.Count == recycled + 2,
            "Retrying a cloud replacement recycles both local files and publishes the new JSON.");

        asked.Clear();
        decisions.Enqueue(new(CloudCollisionAction.Skip, ApplyToAll: true));
        result = await TransferAsync(sync, [Entry(snapshot, "A1"), Entry(snapshot, "A2")], CloudTransferMode.Download, explicitSelection: true);
        Check(result.Skipped == 2 && asked.Count == 1 && asked[0].Remaining == 1, "Apply to all reuses the decision for the same kind of collision.");

        snapshot = await LoadAsync(sync);
        decisions.Enqueue(new(CloudCollisionAction.Skip, ApplyToAll: true));
        await TransferAsync(sync, snapshot.Entries, CloudTransferMode.Download);
        Check(store.LoadSlots().Slots.Single(s => s.FilePath == slot.FilePath).State.Iterations == 75,
            "First PC receives changes made on the second PC.");
        Check(store.Load().Count(s => s.SaveName == "Spiral") == 1, "Download all brings the cloud namesake once the local copy was renamed.");

        server.Saves.Remove(id);
        snapshot = await LoadAsync(sync);
        Check(Entry(snapshot, "Test").State == CloudEntryState.CloudDeleted, "Remote deletion is shown.");
        creates = server.Creates;
        decisions.Enqueue(new(CloudCollisionAction.Skip, ApplyToAll: true));
        result = await TransferAsync(sync, snapshot.Entries, CloudTransferMode.Sync);
        Check(result.DeletedElsewhere == 1 && server.Creates == creates && File.Exists(slot.FilePath),
            "Remote deletion must not erase local data or be silently resurrected.");
        asked.Clear();
        decisions.Enqueue(new(CloudCollisionAction.Restore));
        await TransferAsync(sync, [Entry(snapshot, "Test")], CloudTransferMode.Upload, explicitSelection: true);
        Check(asked.Single().Kind == CloudCollisionKind.CloudDeleted && server.Creates == creates + 1 &&
              Entry(await LoadAsync(sync), "Test").State == CloudEntryState.Synced, "Explicit upload restores a deleted cloud save after asking.");

        await sync.RenameAsync(Entry(await LoadAsync(sync), "Test"), "Test renamed", default);
        snapshot = await LoadAsync(sync);
        Check(Entry(snapshot, "Test renamed").State == CloudEntryState.Synced && server.Saves.Values.Any(s => s.Name == "Test renamed") &&
              store.LoadSlots().Slots.Any(s => s.State.SaveName == "Test renamed" && Path.GetFileNameWithoutExtension(s.FilePath) == "Test renamed"),
            "Renaming a synchronized save renames it in the cloud and on disk.");
        CloudSyncEntry twin = Entry(snapshot, "Twin");
        result = await sync.DeleteRemoteAsync([twin], null, default);
        Check(result.Deleted == 1 && !server.Saves.ContainsKey(twin.Remote!.Id) && Entry(await LoadAsync(sync), "Twin").State == CloudEntryState.CloudDeleted,
            "Deleting from the cloud keeps the local file and a tombstone link.");

        Guid foreign = Guid.NewGuid();
        server.Saves[foreign] = new(foreign, "Foreign", 1, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "{\"format\":\"OtherApp\"}");
        snapshot = await LoadAsync(sync);
        Check(Entry(snapshot, "Foreign").State == CloudEntryState.Unsupported, "Other formats are listed as unsupported.");
        decisions.Enqueue(new(CloudCollisionAction.Skip, ApplyToAll: true));
        result = await TransferAsync(sync, snapshot.Entries, CloudTransferMode.Download);
        Check(result.Unsupported == 1 && !store.Load().Any(s => s.SaveName == "Foreign"), "Other formats are never imported.");
        server.Saves.Remove(foreign);

        int cloudCount = server.Saves.Count;
        decisions.Enqueue(new(CloudCollisionAction.KeepBoth, "PC1 · "));
        await TransferAsync(sync, [Entry(snapshot, "A1")], CloudTransferMode.Download, explicitSelection: true);
        Check(store.Load().Where(s => s.SaveName.EndsWith("A1")).Select(s => (s.SaveName, s.Iterations)).Order()
                  .SequenceEqual(new[] { ("A1", 2), ("PC1 · A1", 1) }) && server.Saves.Count == cloudCount,
            "Keep both on download renames the local version, brings the cloud one and changes nothing in the cloud.");
        store.Delete(store.LoadSlots().Slots.Single(s => s.State.SaveName == "Galaxy"));
        snapshot = await LoadAsync(sync);
        Check(Entry(snapshot, "Galaxy").State == CloudEntryState.LocalDeleted, "Local deletion is shown.");
        decisions.Enqueue(new(CloudCollisionAction.Restore));
        await TransferAsync(sync, [Entry(snapshot, "Galaxy")], CloudTransferMode.Download, explicitSelection: true);
        Check(Entry(await LoadAsync(sync), "Galaxy").State == CloudEntryState.Synced, "Explicit download restores a deleted local copy after asking.");
        store.Save(new("Solo", 3));
        await sync.RenameAsync(Entry(await LoadAsync(sync), "Solo"), "Solo renamed", default);
        Check(Entry(await LoadAsync(sync), "Solo renamed").State == CloudEntryState.LocalOnly && !store.Load().Any(s => s.SaveName == "Solo"),
            "Renaming a local-only save stays on this PC.");

        var otherIndex = new CloudSyncIndex(client.Server, "other@example.invalid");
        Check(otherIndex.Links.Count == 0, "Sync mappings must be account-scoped.");

        CloudSave remaining = server.Saves.Values.First(s => s.Name == "Galaxy");
        string hostile = remaining.JsonData!.Replace("\"Mandelbrot\"", "\"../Settings\"");
        await ExpectCloudAsync<InvalidOperationException>(() => Task.FromResult(CloudSaveRepository.Import(remaining with { JsonData = hostile })));
        await ExpectCloudAsync<InvalidOperationException>(() => Task.FromResult(CloudSaveRepository.ResolvePath("../Settings/escape.json")));
        await ExpectCloudAsync<InvalidOperationException>(() => Task.FromResult(CloudSaveRepository.Decode(remaining with { JsonData = "{\"format\":\"OtherApp\"}" })));
        server.Edit(remaining.Id, 80);
        await ExpectCloudAsync<CloudApiException>(() => client.DeleteAsync(remaining.Id, remaining.Revision, default));
        Check(server.Saves.ContainsKey(remaining.Id), "Stale delete must preserve the cloud save.");
        CloudSave latest = await client.GetAsync(remaining.Id, default);
        await client.DeleteAsync(latest.Id, latest.Revision, default);
        Check(!server.Saves.ContainsKey(latest.Id), "DELETE uses the current revision and accepts 204.");

        // Real DPAPI in an isolated data root; no real credentials or account are used.
        var dpapi = new CloudCredentialStore("https://verification.invalid");
        dpapi.Write(new() { Email = "test@example.invalid", RefreshToken = "DPAPI-TEST-SECRET" });
        Check(dpapi.Read()?.RefreshToken == "DPAPI-TEST-SECRET", "DPAPI must round-trip for current Windows user.");
        string encryptedFile = Directory.GetFiles(AppPaths.SettingsDirectory, "*.dpapi").Single();
        Check(!Encoding.UTF8.GetString(File.ReadAllBytes(encryptedFile)).Contains("DPAPI-TEST-SECRET"), "Refresh token must not be plaintext on disk.");
        dpapi.Delete();
        Check(dpapi.Read() is null, "Logout deletes protected credential.");

        foreach (CloudCollisionKind kind in Enum.GetValues<CloudCollisionKind>())
            new CloudConflictWindow(new(kind, CloudTransferMode.Sync, local, latest, 1)).Close();
        var manager = new CloudSaveManagerWindow(connectOnLoad: false, client: client);
        manager.ShowEntriesForPreview(client.Email!, (await LoadAsync(sync)).Entries, "Verification");
        manager.ShowLoginForPreview("Verification");
        manager.Close();
        // Change the local file after the PUT body was captured, before the response arrives.
        CloudSyncEntry renameEntry = Entry(await LoadAsync(sync), "Test renamed");
        var renameSlot = store.LoadSlots().Slots.Single(s => s.State.SaveName == "Test renamed");
        CloudLink renameLink = index.Find(renameEntry.Local!)!;
        server.BeforePut = () => store.Save(new("Test renamed", 99), renameSlot);
        await ExpectCloudAsync<InvalidOperationException>(() => sync.RenameAsync(renameEntry, "Raced rename", default));
        Check(store.Load().Single(s => s.SaveName == "Test renamed").Iterations == 99 &&
              index.Find(CloudSaveRepository.ReadLocal(renameSlot.FilePath)) == renameLink &&
              server.Saves[renameEntry.Remote!.Id].Name == "Raced rename" &&
              server.Iterations(renameEntry.Remote.Id) == renameSlot.State.Iterations &&
              (await LoadAsync(sync)).Entries.Single(e => e.Remote?.Id == renameEntry.Remote.Id).State == CloudEntryState.BothChanged,
            "A local edit during rename must survive and must not be indexed as synchronized.");

        Console.WriteLine("PASS cloud regressions: refresh recovery and concurrent rename.");
        await VerifyCloudTlsAsync();
        await client.LogoutAsync();
        Console.WriteLine("PASS cloud: rotation, concurrency, expiry, retry limit, DPAPI, JSON limits, sync states, upload/download all, name collisions, apply to all, conflicts, deletions, rename, unsupported format, account isolation, safe import, TLS, XAML.");
    }

    private static async Task ExpectCloudAsync<T>(Func<Task> action) where T : Exception
    {
        try { await action(); }
        catch (T) { return; }
        throw new InvalidOperationException("Expected cloud exception " + typeof(T).Name);
    }

    private sealed record CloudTestState(string SaveName, int Iterations);

    private static async Task VerifyRefreshRecoveryAsync()
    {
        foreach (string failure in new[] { "network", "cancel", "timeout", "server", "malformed" })
        {
            var vault = new MemoryCloudVault { Value = new() { Email = "retry@example.invalid", RefreshToken = "initial" } };
            var server = new FakeCloudServer();
            using var client = new FractalCloudClient(new HttpClient(server) { BaseAddress = new("https://cloud.invalid") }, vault);
            using var cancellation = new CancellationTokenSource();
            server.RefreshResponse = () => failure switch
            {
                "network" => throw new HttpRequestException("Offline"),
                "cancel" => Cancel(),
                "timeout" => throw new TaskCanceledException("Timeout"),
                "server" => new(HttpStatusCode.ServiceUnavailable),
                _ => new(HttpStatusCode.OK) { Content = new StringContent("not-json") }
            };
            HttpResponseMessage Cancel()
            {
                cancellation.Cancel();
                throw new OperationCanceledException(cancellation.Token);
            }
            switch (failure)
            {
                case "network": await ExpectCloudAsync<HttpRequestException>(() => client.ListAsync(cancellation.Token)); break;
                case "cancel" or "timeout": await ExpectCloudAsync<OperationCanceledException>(() => client.ListAsync(cancellation.Token)); break;
                case "server": await ExpectCloudAsync<CloudApiException>(() => client.ListAsync(cancellation.Token)); break;
                default: await ExpectCloudAsync<JsonException>(() => client.ListAsync(cancellation.Token)); break;
            }
            Check(client.HasSession && client.Email == "retry@example.invalid" && vault.Value?.RefreshToken == "initial",
                $"Refresh {failure} must preserve the session and persistent token.");
            server.RefreshResponse = null;
            await client.ListAsync(default);
            Check(vault.Value?.RefreshToken == "refresh-2", $"Refresh must recover after {failure}.");
        }
    }
    private sealed class MemoryCloudVault : ICloudCredentialStore
    {
        public CloudCredential? Value;
        public CloudCredential? Read() => Value;
        public void Write(CloudCredential credential) => Value = credential;
        public void Delete() => Value = null;
    }

    private sealed class FakeCloudServer : HttpMessageHandler
    {
        public int Refreshes, MaxRefreshesInFlight, UnauthorizedResponses, Creates;
        private int _inFlight;
        public bool FailRefresh, LastLoginHasPassword, JsonDataWasString, RaceNextPut;
        public int LoginLifetime = 3600;
        public HttpStatusCode? ForcedStatus;
        public Func<HttpResponseMessage>? RefreshResponse;
        public Action? BeforePut;
        public Dictionary<Guid, CloudSave> Saves { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            string path = request.RequestUri!.AbsolutePath;
            JsonObject? body = request.Content is null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync(token))!.AsObject();
            if (path == "/auth/login")
            {
                LastLoginHasPassword = body?["password"]?.GetValue<string>() == "test-password";
                return Json(new { tokenType = "Bearer", accessToken = "login-access", refreshToken = "login-refresh", expiresIn = LoginLifetime });
            }
            if (path == "/auth/refresh")
            {
                MaxRefreshesInFlight = Math.Max(MaxRefreshesInFlight, Interlocked.Increment(ref _inFlight));
                await Task.Delay(15, token);
                Interlocked.Decrement(ref _inFlight);
                Refreshes++;
                Check(body?["refreshToken"] is not null, "refresh contract");
                if (RefreshResponse is { } refreshResponse) return refreshResponse();
                return FailRefresh ? new(HttpStatusCode.Unauthorized) : Json(new
                { tokenType = "Bearer", accessToken = "access-" + Refreshes, refreshToken = "refresh-" + Refreshes, expiresIn = 3600 });
            }
            Check(request.Headers.Authorization?.Scheme == "Bearer", "Every save request must carry bearer authorization.");
            if (ForcedStatus is { } forced) { ForcedStatus = null; return new(forced); }
            if (UnauthorizedResponses > 0) { UnauthorizedResponses--; return new(HttpStatusCode.Unauthorized); }
            if (path == "/api/saves" && request.Method == HttpMethod.Get)
                return Json(Saves.Values.Select(s => s with { JsonData = null }).ToList());
            if (path == "/api/saves" && request.Method == HttpMethod.Post)
            {
                JsonDataWasString = body!["jsonData"]!.GetValueKind() == JsonValueKind.String;
                Guid createdId = Guid.NewGuid();
                var created = new CloudSave(createdId, body["name"]!.GetValue<string>(), 1, DateTimeOffset.UtcNow,
                    DateTimeOffset.UtcNow, body["jsonData"]!.GetValue<string>());
                Saves.Add(createdId, created);
                Creates++;
                return Json(created with { JsonData = null }, HttpStatusCode.Created);
            }
            Guid id = Guid.Parse(path.Split('/').Last());
            if (!Saves.TryGetValue(id, out CloudSave? current)) return new(HttpStatusCode.NotFound);
            if (request.Method == HttpMethod.Get) return Json(current);
            if (request.Method == HttpMethod.Put)
            {
                Action? beforePut = BeforePut;
                BeforePut = null;
                beforePut?.Invoke();
                if (RaceNextPut) { RaceNextPut = false; Edit(id, 99); current = Saves[id]; }
                if (body!["revision"]!.GetValue<long>() != current.Revision) return new(HttpStatusCode.Conflict);
                current = current with { Name = body["name"]!.GetValue<string>(), JsonData = body["jsonData"]!.GetValue<string>(), Revision = current.Revision + 1 };
                Saves[id] = current;
                // The actual API's update reply omits CreatedAt and JsonData.
                return Json(new { current.Id, current.Name, current.Revision, current.UpdatedAt });
            }
            if (request.Method == HttpMethod.Delete)
            {
                if (request.RequestUri.Query != "?revision=" + current.Revision) return new(HttpStatusCode.Conflict);
                Saves.Remove(id);
                return new(HttpStatusCode.NoContent);
            }
            throw new InvalidOperationException("Unexpected fake API request.");
        }
        public int Iterations(Guid id) => JsonNode.Parse(Saves[id].JsonData!)!["state"]!["Iterations"]!.GetValue<int>();
        public void Edit(Guid id, int iterations)
        {
            CloudSave save = Saves[id];
            JsonObject payload = JsonNode.Parse(save.JsonData!)!.AsObject();
            payload["state"]!["Iterations"] = iterations;
            Saves[id] = save with { JsonData = payload.ToJsonString(), Revision = save.Revision + 1 };
        }
        private static HttpResponseMessage Json<T>(T value, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = JsonContent.Create(value) };
    }

    private static async Task VerifyCloudTlsAsync()
    {
        using RSA rootKey = RSA.Create(2048);
        var rootRequest = new CertificateRequest("CN=Verification Root", rootKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        rootRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        rootRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        using X509Certificate2 root = rootRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-5), DateTimeOffset.UtcNow.AddDays(5));
        using RSA leafKey = RSA.Create(2048);
        var leafRequest = new CertificateRequest("CN=cloud.test", leafKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder(); san.AddDnsName("cloud.test");
        leafRequest.CertificateExtensions.Add(san.Build());
        leafRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        leafRequest.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") }, true));
        using var publicLeaf = leafRequest.Create(root, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1), RandomNumberGenerator.GetBytes(16));
        using var leaf = publicLeaf.CopyWithPrivateKey(leafKey);
        using var expiredPublic = leafRequest.Create(root, DateTimeOffset.UtcNow.AddDays(-3), DateTimeOffset.UtcNow.AddDays(-2), RandomNumberGenerator.GetBytes(16));
        using var expired = expiredPublic.CopyWithPrivateKey(leafKey);
        using RSA otherKey = RSA.Create(2048);
        var otherRequest = new CertificateRequest("CN=Other Root", otherKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        otherRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        using var otherRoot = otherRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        await VerifyCloudTlsConnectionAsync(root, leaf, "cloud.test", true, "TLS accepts selected root and matching name.");
        await VerifyCloudTlsConnectionAsync(root, leaf, "wrong.test", false, "TLS rejects mismatched name.");
        await VerifyCloudTlsConnectionAsync(otherRoot, leaf, "cloud.test", false, "TLS rejects unknown root.");
        await VerifyCloudTlsConnectionAsync(root, expired, "cloud.test", false, "TLS rejects expired certificate.");
    }

    private static async Task VerifyCloudTlsConnectionAsync(X509Certificate2 root, X509Certificate2 leaf,
        string hostname, bool shouldAccept, string scenario)
    {
        // Schannel cannot use the ephemeral key returned by CopyWithPrivateKey.
        // DefaultKeySet uses a temporary key container cleaned up on certificate disposal.
        using var serverCertificate = X509CertificateLoader.LoadPkcs12(leaf.Export(X509ContentType.Pfx), null);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var endpoint = (IPEndPoint)listener.LocalEndpoint;
        Exception? serverError = null;
        Task serve = Task.Run(async () =>
        {
            try
            {
                using TcpClient peer = await listener.AcceptTcpClientAsync(timeout.Token);
                using var tls = new SslStream(peer.GetStream());
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = serverCertificate }, timeout.Token);
                using var reader = new StreamReader(tls, Encoding.ASCII, leaveOpen: true);
                while (await reader.ReadLineAsync(timeout.Token) is { Length: > 0 }) { }
                await tls.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nOK"), timeout.Token);
            }
            catch (Exception e) when (e is IOException or AuthenticationException or OperationCanceledException)
            { serverError = e; }
        });
        using SocketsHttpHandler handler = CloudConnection.CreateHandler(root);
        handler.UseProxy = false;
        handler.ConnectCallback = async (_, token) =>
        {
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
            try
            {
                await socket.ConnectAsync(endpoint, token);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        };
        using var http = new HttpClient(handler);
        HttpRequestException? clientError = null;
        try
        {
            using var response = await http.GetAsync("https://" + hostname, timeout.Token);
            Check(response.StatusCode == HttpStatusCode.OK && await response.Content.ReadAsStringAsync(timeout.Token) == "OK",
                scenario + " Local TLS server must return its complete HTTP response.");
        }
        catch (HttpRequestException e) { clientError = e; }
        finally
        {
            // A failed connect must not leave AcceptTcpClientAsync waiting for the full timeout.
            timeout.Cancel();
            await serve;
        }
        if (clientError is not null &&
            (clientError.HttpRequestError != HttpRequestError.SecureConnectionError ||
             clientError.InnerException is not AuthenticationException))
            throw new InvalidOperationException(
                scenario + " Local TLS transport failed; certificate validation was not verified. " +
                "Allow loopback socket connections when running cloud verification (outside a network-restricted sandbox). " +
                "Server: " + serverError?.Message, clientError);

        // Only TLS authentication failures count as rejection; socket/HTTP failures cannot pass negative cases.
        Check(shouldAccept ? clientError is null : clientError is not null,
            $"{scenario} Client: {clientError?.ToString() ?? "accepted"}; server: {serverError?.ToString() ?? "completed"}");
    }

    private static async Task VerifyCloudLiveAsync()
    {
        // Public GET only. Never reads a credential store or writes to the VPS.
        using HttpClient http = CloudConnection.Load().CreateHttpClient();
        using var root = await http.GetAsync("/");
        Check(root.IsSuccessStatusCode && (await root.Content.ReadAsStringAsync()).Contains("FractalCloud"), "VPS HTTPS must validate with embedded root.");
        using var saves = await http.GetAsync("/api/saves");
        Check(saves.StatusCode == HttpStatusCode.Unauthorized, "Save listing must require authentication.");
        Console.WriteLine("PASS cloud-live: real VPS certificate validated; anonymous saves request rejected with 401.");
    }
}
