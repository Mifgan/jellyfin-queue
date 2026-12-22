"""Run after server_check.py's set-up, with no scan running. Prints the queue estimate as it drains."""
exec(open(__file__.replace('queue_eta_check', 'server_check'), encoding='utf-8').read().split("try:\n    urllib")[0])
items = call('GET', '/Items?Recursive=true&IncludeItemTypes=Movie&Limit=1500')['Items']
for item in items:
    call('POST', f"/Items/{item['Id']}/Refresh?MetadataRefreshMode=FullRefresh")
start = time.time()
for _ in range(60):
    s = call('GET', '/Queue/Status')
    print('t %.0f queued %d left %s scans %d' % (time.time() - start, len(s['Queue']), s.get('QueueSecondsLeft'), len(s['Scans'])), flush=True)
    if not s['Queue']:
        break
    time.sleep(5)
