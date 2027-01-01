using Jellyfin.Plugin.Queue;

var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {what}");
    failures += ok ? 0 : 1;
}

var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
Guid a = Guid.NewGuid(), b = Guid.NewGuid();
var two = new LibraryFolders(Guid.NewGuid(), "Films", new[] { a, b });
var tracker = new ScanTracker();

tracker.Started(two, a, start);
tracker.Progressed(two, a, 50, start);
Check(tracker.Active(start).Single().Percent == 25, "half of the first of two folders is 25%");
tracker.Completed(two, a, start);
Check(tracker.Active(start.AddSeconds(5)).Single() is { Percent: 50, FoldersDone: 1 }, "scan stays listed between folders");
tracker.Started(two, b, start);
tracker.Completed(two, b, start);
Check(tracker.Active(start).Count == 0 && tracker.Finished().Count == 1, "finishing both folders ends the scan once");

tracker.Started(two, a, start);
tracker.Completed(two, a, start);
Check(tracker.Active(start.AddMinutes(3)).Count == 0, "a scan of only one folder is closed after a quiet spell");

tracker.Started(two, a, start);
Check(tracker.Active(start.AddHours(1)).Count == 1, "a slow running folder is never dropped");

tracker.Clear(_ => false);
tracker.Completed(two, a, start);
Check(tracker.Active(start).Count == 0, "completion without a start is ignored");

// Nothing asks for progress while the page is closed, so a new scan must not inherit an old clock.
var days = start.AddDays(3);
var part = new ScanTracker();
part.Started(two, a, start);
part.Completed(two, a, start.AddSeconds(40));
part.Started(two, a, days);
Check(part.Active(days).Single().ElapsedSeconds == 0, "a scan after an unwatched part scan starts at zero");
Check(part.Finished().Single().Seconds == 40, "the part scan is still listed as finished");
var lost = new ScanTracker();
lost.Started(two, a, start);
lost.Started(two, b, days);
Check(lost.Active(days).Single() is { ElapsedSeconds: 0, Percent: 0 }, "a folder that never finished is forgotten by the next scan");
Check(lost.Finished().Count == 0, "and is not listed as finished");
lost.Started(two, b, days.AddSeconds(30));
Check(lost.Active(days.AddSeconds(30)).Single().ElapsedSeconds == 0, "scanning the same folder again starts at zero");
var pair = new ScanTracker();
pair.Started(two, a, start);
pair.Completed(two, a, start.AddSeconds(60));
pair.Started(two, b, start.AddSeconds(61));
Check(pair.Active(start.AddSeconds(61)).Single() is { ElapsedSeconds: 61, Percent: 50 }, "the next folder of one scan keeps the clock");

var folder = Directory.CreateTempSubdirectory().FullName;
foreach (var file in new[] { "Film.mkv", "Film.eng.srt", "Film.dut.forced.0.ass", "Film 2.eng.srt", "Film.nfo" })
{
    File.WriteAllText(Path.Combine(folder, file), string.Empty);
}

var subtitles = SubtitleFiles.Find("Film", folder, Path.Combine(folder, "missing"));
Check(subtitles.Count == 2, "only this video's subtitle files are found");
Check(subtitles.Select(f => SubtitleFiles.Language("Film", f)).Order().SequenceEqual(new[] { "dut", "eng" }), "language is read from the file name");
Directory.Delete(folder, true);

var timed = new ScanTracker();
timed.Started(two, a, start);
for (var step = 1; step <= 30; step++)
{
    timed.Progressed(two, a, 2 * step, start.AddSeconds(10 * step));
}

Check(timed.Active(start.AddSeconds(300)).Single() is { ElapsedSeconds: 300, SecondsLeft: 700 }, "time left follows the recent pace");
timed.Progressed(two, a, 90, start.AddSeconds(310));
Check(timed.Active(start.AddSeconds(310)).Single().SecondsLeft is null, "no estimate straight after a jump");
timed.Progressed(two, a, 92, start.AddSeconds(330));
Check(timed.Active(start.AddSeconds(330)).Single().SecondsLeft == 1080, "a jump does not count towards the pace");
Check(timed.Active(start.AddSeconds(1000)).Single().SecondsLeft is null, "no estimate after a long stall");
timed.Completed(two, a, start.AddSeconds(600));
timed.Started(two, b, start.AddSeconds(600));
timed.Completed(two, b, start.AddSeconds(630));
Check(timed.Finished().Single().Seconds == 630, "a finished scan records how long it took");

var estimator = new QueueEstimator();
var waiting = Enumerable.Range(0, 30).Select(_ => Guid.NewGuid()).ToList();
Check(estimator.SecondsLeft(waiting, start) is null, "no estimate from a single look");
Check(estimator.SecondsLeft(waiting.Skip(10).ToList(), start.AddSeconds(20)) == 40, "10 gone in 20 s leaves 40 s for 20");
Check(estimator.SecondsLeft(waiting.Skip(10).ToList(), start.AddMinutes(5)) is null, "an old pace is forgotten");
var held = new QueueEstimator();
held.SecondsLeft(waiting, start);
held.SecondsLeft(waiting, start.AddSeconds(50));
held.SecondsLeft(waiting, start.AddSeconds(100));
Check(held.SecondsLeft(waiting.Skip(10).ToList(), start.AddSeconds(120)) == 40, "waiting behind a scan is not counted");
var refreshes = new FolderRefreshes();
Guid root = Guid.NewGuid(), top = Guid.NewGuid(), artist = Guid.NewGuid(), album = Guid.NewGuid(), disc = Guid.NewGuid();
var tops = new HashSet<Guid> { top };
var one = refreshes.Started(album, new[] { artist, top, root }, tops, () => "Album");
Check(one is { Name: "Album" }, "a folder refreshed by itself is listed");
Check(refreshes.Started(disc, new[] { album, artist, top, root }, tops, () => "Disc") is null, "folders inside it are not listed again");
refreshes.Completed(disc);
var singles = new ScanTracker();
singles.Started(one!, album, start);
singles.Clear(refreshes.IsSingle);
Check(singles.Active(start).Count == 1, "it stays listed during the scheduled scan");
Check(refreshes.Completed(album) == one, "its completion is recognised");
singles.Completed(one!, album, start.AddSeconds(8));
Check(singles.Finished().Single() is { Library: "Album", Seconds: 8 }, "it is then listed as finished");
refreshes.Started(top, new[] { root }, tops, () => "Top");
Check(refreshes.Started(artist, new[] { top, root }, tops, () => "Artist") is null, "folders inside a library scan are not listed");
Check(new FolderRefreshes().Started(Guid.NewGuid(), new[] { root }, tops, () => "Other") is null, "folders outside the libraries are not listed");
var items = new ItemRefreshes();
Guid film = Guid.NewGuid(), marker = Guid.NewGuid();
items.Requested(film, marker, "Film", start);
Check(items.Check(_ => true, _ => null, start.AddSeconds(30)).Count == 0 && items.Running(start.AddSeconds(30)).Count == 0, "a queued item is not yet running");
items.Check(id => id == marker, _ => start.AddDays(-1), start.AddSeconds(40));
Check(items.Running(start.AddSeconds(45)).Single() is { ElapsedSeconds: 5 }, "it runs while only its marker is queued");
Check(items.Check(_ => false, _ => null, start.AddSeconds(48)).Single() is { Seconds: 8 }, "it ends when the marker has gone");
Check(!items.Any, "a finished item is forgotten");
items.Requested(film, marker, "Film", start);
Check(items.Check(id => id == marker, _ => start.AddSeconds(3), start.AddSeconds(9)).Single() is { Seconds: 3 }, "a newer refresh time ends it sooner");
var schedule = new SubtitleCheckSchedule();
Check(schedule.Start(start, false), "the first look for missing subtitles always searches");
Check(!schedule.Start(start.AddMinutes(15), false), "nothing changed, so no search");
Check(schedule.Start(start.AddMinutes(30), true), "changed subtitle settings lead to a search");
schedule.Changed();
Check(schedule.Start(start.AddMinutes(45), false), "a changed video leads to a search at the next look");
Check(!schedule.Start(start.AddMinutes(60), false), "one change leads to one search");
Check(schedule.Start(start.AddMinutes(105), false), "an hour without changes still gets a safety search");
Check(schedule.Hurry(start.AddMinutes(110)) == SubtitleCheckSchedule.Settle, "a listed video that changes is looked at shortly");
Check(schedule.Hurry(start.AddMinutes(110).AddSeconds(15)) is null, "more updates do not push that look back");
Check(schedule.Start(start.AddMinutes(110).AddSeconds(20), false), "the early look searches");
Check(schedule.Hurry(start.AddMinutes(110).AddSeconds(30)) == TimeSpan.FromSeconds(110), "updates cannot cause searches closer than two minutes apart");
return failures;
