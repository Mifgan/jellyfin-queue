export default function (view) {
    const find = (selector) => view.querySelector(selector);
    let timer = 0;
    let shown = false;
    let busy = false;
    const painted = new Map();

    // Names come from your files, so they are only ever added as plain text.
    function add(parent, tag, text) {
        const element = document.createElement(tag);
        element.textContent = text;
        parent.appendChild(element);
        return element;
    }

    // Rebuilding what has not changed costs work and loses text selections.
    function changed(selector, content) {
        const key = JSON.stringify(content);
        if (painted.get(selector) === key) {
            return false;
        }
        painted.set(selector, key);
        return true;
    }

    function list(selector, rows, empty) {
        if (!changed(selector, rows)) {
            return;
        }
        const box = find(selector);
        box.textContent = '';
        if (!rows.length) {
            add(box, 'p', empty);
            return;
        }
        const ul = add(box, 'ul', '');
        rows.forEach((row) => add(ul, 'li', row));
    }

    const time = (value) => new Date(value).toLocaleString('en-GB');

    function duration(seconds) {
        const total = Math.round(seconds);
        if (total < 60) {
            return `${total} s`;
        }
        const minutes = Math.round(total / 60);
        return minutes < 60 ? `${minutes} min` : `${Math.floor(minutes / 60)} h ${minutes % 60} min`;
    }

    function request(path) {
        return ApiClient.ajax({ type: 'GET', url: ApiClient.getUrl('Queue/' + path), dataType: 'json' });
    }

    function showScans(status) {
        const lines = [];
        if (status.ScheduledScanRunning) {
            lines.push({ tag: 'p', text: 'The scheduled library scan is running. Follow it under Scheduled Tasks.' });
        } else if (!status.Scans.length && !status.Refreshes.length) {
            lines.push({ tag: 'p', text: 'Nothing is being scanned or refreshed.' });
        }
        status.Scans.forEach((scan) => {
            const folders = scan.FolderCount > 1 ? `, ${scan.FoldersDone} of ${scan.FolderCount} folders done` : '';
            const left = scan.SecondsLeft == null ? 'estimating time left' : `about ${duration(scan.SecondsLeft)} left`;
            lines.push({ tag: 'div', text: `${scan.Library}: ${Math.floor(scan.Percent)}%${folders} - ${duration(scan.ElapsedSeconds)} so far, ${left}`, percent: scan.Percent });
        });
        status.Refreshes.forEach((item) => lines.push({ tag: 'div', text: `${item.Name}: refreshing - ${duration(item.ElapsedSeconds)} so far` }));

        if (!changed('.qScans', lines)) {
            return;
        }
        const box = find('.qScans');
        box.textContent = '';
        lines.forEach((line) => {
            add(box, line.tag, line.text);
            if (line.percent !== undefined) {
                const bar = add(box, 'progress', '');
                bar.max = 100;
                bar.value = line.percent;
                bar.style.width = '100%';
            }
        });
    }

    function refresh() {
        return request('Status').then((status) => {
            find('.qError').style.display = 'none';
            showScans(status);
            find('.qQueueTitle').textContent = `Waiting to refresh (${status.Queue.length})`;
            find('.qEstimate').textContent = status.QueueSecondsLeft == null ? '' : `About ${duration(status.QueueSecondsLeft)} left for the whole queue.`;
            list('.qQueue', status.Queue.map((q) => `${q.Name} (${q.User || q.Library || q.Type})${q.MissingSubtitles.length ? ` - missing subtitles: ${q.MissingSubtitles.join(', ')}` : ''}`), 'Nothing is waiting.');
            list('.qEvents', status.SubtitleEvents.map((e) => `${time(e.At)}: ${e.Result} - ${e.Name}${e.Detail ? ` - ${e.Detail}` : ''}`), 'Nothing yet.');
            list('.qFinished', status.FinishedScans.map((s) => `${time(s.At)}: ${s.Library} - took ${duration(s.Seconds)}`), 'None since Jellyfin started.');
        }).catch(() => {
            const error = find('.qError');
            error.textContent = 'Jellyfin did not answer. Trying again.';
            error.style.display = '';
        });
    }

    // One request at a time, and none while the page or the browser tab is out of sight.
    function loop() {
        clearTimeout(timer);
        if (!shown || document.hidden || busy) {
            return;
        }
        busy = true;
        refresh().finally(() => {
            busy = false;
            if (shown && !document.hidden) {
                timer = setTimeout(loop, 3000);
            }
        });
    }

    view.addEventListener('viewshow', () => {
        shown = true;
        document.addEventListener('visibilitychange', loop);
        loop();
    });
    view.addEventListener('viewbeforehide', () => {
        shown = false;
        clearTimeout(timer);
        document.removeEventListener('visibilitychange', loop);
    });
}
