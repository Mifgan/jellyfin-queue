"""Run after server_check.py's set-up. Prints the estimates during a long scan and a long queue."""
exec(open(__file__.replace('eta_check', 'server_check'), encoding='utf-8').read().split("try:\n    urllib")[0])
library = call('GET', '/Library/VirtualFolders')[0]
call('POST', f"/Items/{library['ItemId']}/Refresh?Recursive=true&MetadataRefreshMode=FullRefresh&ImageRefreshMode=Default")
start = time.time()
while time.time() - start < 480:
    s = call('GET', '/Queue/Status')
    if s['Scans']:
        x = s['Scans'][0]
        print('scan %.1f%% elapsed %.0f left %s' % (x['Percent'], x['ElapsedSeconds'], x.get('SecondsLeft')), flush=True)
    elif time.time() - start > 10:
        break
    time.sleep(10)
print('finished', s['FinishedScans'][:1])

items = call('GET', '/Items?Recursive=true&IncludeItemTypes=Movie')['Items']
print('--- queue of', min(len(items), 400))
for item in items[:400]:
    call('POST', f"/Items/{item['Id']}/Refresh?MetadataRefreshMode=FullRefresh")
for _ in range(12):
    s = call('GET', '/Queue/Status')
    print('queued', len(s['Queue']), 'left', s.get('QueueSecondsLeft'), flush=True)
    if not s['Queue']:
        break
    time.sleep(10)
