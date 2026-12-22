"""Refreshes single tracks on the throwaway server on 127.0.0.1:8097 and reports what the plugin sees."""
import pathlib, time

exec((pathlib.Path(__file__).parent / 'server_check.py').read_text(encoding='utf-8').split("try:\n    urllib")[0])

user = call('GET', '/Users')[0]['Id']
tracks = call('GET', f'/Items?userId={user}&Recursive=true&IncludeItemTypes=Audio&SortBy=SortName&Limit=4')['Items']
library = call('GET', '/Library/VirtualFolders')[0]['ItemId']


def refresh(item, mode, replace='false'):
    call('POST', f'/Items/{item}/Refresh?MetadataRefreshMode={mode}&ImageRefreshMode={mode}&ReplaceAllMetadata={replace}')


def watch(seconds):
    seen, end = None, time.time() + seconds
    while time.time() < end:
        s = call('GET', '/Queue/Status')
        line = ([x['Library'] for x in s['Scans']], [x['Name'] for x in s['Refreshes']], len(s['Queue']),
                [(x['Library'], x['Seconds']) for x in s['FinishedScans']])
        if line != seen:
            print('scans=%s refreshing=%s queued=%d finished=%s' % line)
            seen = line
        time.sleep(0.3)


for track, mode, replace in ((0, 'Default', 'false'), (1, 'FullRefresh', 'false'), (2, 'FullRefresh', 'true')):
    print('---', mode, 'replace =', replace)
    refresh(tracks[track]['Id'], mode, replace)
    watch(5)
print('--- same track, Default again')
refresh(tracks[0]['Id'], 'Default')
watch(5)
print('--- behind a library refresh')
refresh(library + '', 'FullRefresh', 'true')
refresh(tracks[3]['Id'], 'Default')
watch(40)
