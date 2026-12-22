"""Refreshes one album on the throwaway server on 127.0.0.1:8097 and reports what the plugin sees."""
import pathlib, time

exec((pathlib.Path(__file__).parent / 'server_check.py').read_text(encoding='utf-8').split("try:\n    urllib")[0])

if not call('GET', '/Library/VirtualFolders'):
    types = [{'Type': t, 'MetadataFetchers': [], 'ImageFetchers': []} for t in ('MusicArtist', 'MusicAlbum', 'Audio')]
    call('POST', '/Library/VirtualFolders?name=Music&collectionType=music&refreshLibrary=true&paths=/media/music',
         {'LibraryOptions': {'PathInfos': [{'Path': '/media/music'}], 'EnableRealtimeMonitor': False, 'TypeOptions': types}})

for _ in range(300):
    albums = call('GET', '/Items?userId=' + call('GET', '/Users')[0]['Id'] + '&Recursive=true&IncludeItemTypes=MusicAlbum&SearchTerm=Test%20Album')['Items']
    tasks = call('GET', '/ScheduledTasks')
    if albums and all(t['State'] == 'Idle' for t in tasks):
        break
    time.sleep(2)
time.sleep(10)
before = call('GET', '/Queue/Status')
print('before:', before['Scans'], before['FinishedScans'])

call('POST', f"/Items/{albums[0]['Id']}/Refresh?Recursive=true&MetadataRefreshMode=FullRefresh&ImageRefreshMode=Default&ReplaceAllMetadata=true")
seen = None
end = time.time() + 90
while time.time() < end:
    s = call('GET', '/Queue/Status')
    line = ([(x['Library'], x['Percent'], x['ElapsedSeconds']) for x in s['Scans']], len(s['Queue']),
            [(x['Library'], x['Seconds']) for x in s['FinishedScans']])
    if line != seen:
        print(f'scans={line[0]} queued={line[1]} finished={line[2]}')
        seen = line
    time.sleep(0.2)
