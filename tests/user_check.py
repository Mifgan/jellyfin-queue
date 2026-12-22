"""Gives a second user a playlist view on the throwaway server on 127.0.0.1:8097 and reports whose
queued views the plugin names. Needs the Music library from album_check.py."""
import pathlib, time

exec((pathlib.Path(__file__).parent / 'server_check.py').read_text(encoding='utf-8').split("try:\n    urllib")[0])

users = call('GET', '/Users')
if len(users) < 2:
    call('POST', '/Users/New', {'Name': 'second', 'Password': seed['TEST_PASS']})
    users = call('GET', '/Users')
tracks = call('GET', f"/Items?userId={users[0]['Id']}&Recursive=true&IncludeItemTypes=Audio&Limit=1")['Items']
for user in users:
    call('POST', '/Playlists', {'Name': 'Mix ' + user['Name'], 'Ids': [tracks[0]['Id']], 'UserId': user['Id']})
time.sleep(5)
views = [v for user in users for v in call('GET', f"/UserViews?userId={user['Id']}")['Items']]
playlists = call('GET', f"/Items?userId={users[0]['Id']}&Recursive=true&IncludeItemTypes=Playlist")['Items']
time.sleep(5)

# A full library refresh holds the queue long enough to look at it.
library = [f for f in call('GET', '/Library/VirtualFolders') if f['CollectionType'] == 'music'][0]
query = '?Recursive=true&MetadataRefreshMode=FullRefresh&ImageRefreshMode=Default&ReplaceAllMetadata=true'
call('POST', f"/Items/{library['ItemId']}/Refresh{query}")
for item in {v['Id'] for v in views if v['Name'] == 'Playlists'} | {p['Id'] for p in playlists}:
    call('POST', f'/Items/{item}/Refresh')
for entry in call('GET', '/Queue/Status')['Queue']:
    print(entry['Name'], '|', entry['Type'], '|', entry.get('User'))
