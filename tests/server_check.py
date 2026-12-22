"""Sets up the throwaway server on 127.0.0.1:8097 and reports what the plugin sees."""
import json, pathlib, sys, time, urllib.parse, urllib.request

BASE = 'http://127.0.0.1:8097'
seed = dict(l.split('=', 1) for l in (pathlib.Path(__file__).parent / 'server-seed.sh').read_text().splitlines() if '=' in l)
AUTH = 'MediaBrowser Client="check", Device="check", DeviceId="check", Version="1"'
token = None


def call(method, path, body=None):
    header = AUTH + (f', Token="{token}"' if token else '')
    request = urllib.request.Request(BASE + path, method=method, data=None if body is None else json.dumps(body).encode(),
                                     headers={'Authorization': header, 'Content-Type': 'application/json'})
    with urllib.request.urlopen(request, timeout=60) as response:
        text = response.read()
        return json.loads(text) if text else None


public = call('GET', '/System/Info/Public')
if not public['StartupWizardCompleted']:
    call('POST', '/Startup/Configuration', {'UICulture': 'en-GB', 'MetadataCountryCode': 'GB', 'PreferredMetadataLanguage': 'en'})
    call('GET', '/Startup/User')
    call('POST', '/Startup/User', {'Name': seed['TEST_USER'], 'Password': seed['TEST_PASS']})
    call('POST', '/Startup/Complete')
token = call('POST', '/Users/AuthenticateByName', {'Username': seed['TEST_USER'], 'Pw': seed['TEST_PASS']})['AccessToken']

try:
    urllib.request.urlopen(BASE + '/Queue/Status', timeout=10)
    print('FAIL status is readable without signing in')
except urllib.error.HTTPError as error:
    print('PASS signed-out request refused', error.code)


def watch(seconds):
    seen = None
    end = time.time() + seconds
    while time.time() < end:
        s = call('GET', '/Queue/Status')
        line = (s['ScheduledScanRunning'], [(x['Library'], x['Percent'], x['FoldersDone'], x['FolderCount']) for x in s['Scans']],
                len(s['Queue']), len(s['FinishedScans']), len(s['SubtitleEvents']))
        if line != seen:
            print('scheduled=%s scans=%s queued=%d finished=%d events=%d' % line)
            seen = line
        time.sleep(0.2)


if not call('GET', '/Library/VirtualFolders'):
    options = {'LibraryOptions': {'PathInfos': [{'Path': '/media/films-a'}, {'Path': '/media/films-b'}],
               'SubtitleDownloadLanguages': ['eng'], 'SaveSubtitlesWithMedia': True, 'EnableRealtimeMonitor': False,
               'TypeOptions': [{'Type': 'Movie', 'MetadataFetchers': [], 'ImageFetchers': []}]}}
    call('POST', '/Library/VirtualFolders?name=Films&collectionType=movies&refreshLibrary=false&paths=/media/films-a&paths=/media/films-b', options)
    print('library added')

library = call('GET', '/Library/VirtualFolders')[0]
print('--- manual scan of one library')
call('POST', f"/Items/{library['ItemId']}/Refresh?Recursive=true&MetadataRefreshMode=Default&ImageRefreshMode=Default")
watch(45)
