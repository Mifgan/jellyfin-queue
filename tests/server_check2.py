"""Run after server_check.py. Restarts the test server, then checks queue marking and subtitle results."""
exec(open(__file__.replace('server_check2', 'server_check'), encoding='utf-8').read().split("if not call('GET', '/Library/VirtualFolders')")[0])
import subprocess

def docker(*args): subprocess.run(['docker', *args], check=True, stdout=subprocess.DEVNULL)
def status(): return call('GET', '/Queue/Status')
def movies(term=''): return call('GET', '/Items?Recursive=true&IncludeItemTypes=Movie&SearchTerm=' + urllib.parse.quote(term))['Items']
def refresh(item): call('POST', f"/Items/{item['Id']}/Refresh?MetadataRefreshMode=FullRefresh")

held = movies('Other 44')[0]
docker('exec', 'queue-test', 'sh', '-c', 'touch /media/hold; rm -f "/media/films-b/Other 44 (2002).eng.srt"')
refresh(held)
time.sleep(10)
docker('restart', 'queue-test')
time.sleep(100)  # The first subtitle check runs a minute after start.

everything = movies()
for item in [i for i in everything if i['Id'] != held['Id']][:110] + [held]:
    refresh(item)
queue = status()['Queue']
print('queued', len(queue), 'marked', sorted((q['Name'], q['MissingSubtitles']) for q in queue if q['MissingSubtitles']))
while status()['Queue']: time.sleep(1)

docker('exec', 'queue-test', 'rm', '/media/hold')
found = call('GET', f"/Items/{held['Id']}/RemoteSearch/Subtitles/eng")
call('POST', f"/Items/{held['Id']}/RemoteSearch/Subtitles/{urllib.parse.quote(found[0]['Id'])}")
time.sleep(40)
print('events', [(e['Result'], e['Name']) for e in status()['SubtitleEvents'][:3]])
