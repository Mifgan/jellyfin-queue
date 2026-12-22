"""Installs from a test feed on the throwaway server on 127.0.0.1:8097, then offers a newer version
and checks that Jellyfin fetches it without being asked. Arguments: the folder the feed is served from, and a plugin DLL built with version 0.5.99."""
import hashlib, io, json, pathlib, subprocess, sys, time, urllib.request, zipfile

prologue = (pathlib.Path(__file__).parent / 'server_check.py').read_text(encoding='utf-8').split("try:\n    urllib")[0]
feed = pathlib.Path(sys.argv[1])
manifest = json.loads((feed / 'manifest.json').read_text())
guid = manifest[0]['guid']
ADDRESS = 'http://host.docker.internal:8098/manifest.json'


def connect():
    for _ in range(90):
        try:
            exec(prologue, globals())
            return
        except Exception:
            time.sleep(2)
    raise SystemExit('FAIL server did not come up')


def restart():
    global token
    subprocess.run(['docker', 'restart', 'queue-test'], check=True, capture_output=True)
    token = None
    time.sleep(5)
    connect()


def queue_plugin():
    return [(p['Version'], p['Status']) for p in call('GET', '/Plugins') if p['Id'].replace('-', '') == guid.replace('-', '')]


def wait_for(what, test):
    for _ in range(60):
        if test():
            print('PASS', what, queue_plugin())
            return
        time.sleep(2)
    raise SystemExit(f'FAIL {what}: {queue_plugin()}')


connect()
call('POST', '/Repositories', [{'Name': 'Queue test', 'Url': ADDRESS, 'Enabled': True}])
first = manifest[0]['versions'][0]['version']
call('POST', f'/Packages/Installed/Queue?assemblyGuid={guid}&repositoryUrl={ADDRESS}')
wait_for('installed from the feed', lambda: any(v == first for v, _ in queue_plugin()))
restart()
wait_for('active after a restart', lambda: (first, 'Active') in queue_plugin())

# A newer version: the same plugin with a raised number.
newer = '0.5.99.0'
package = manifest[0]['versions'][0]
old = zipfile.ZipFile(feed / package['sourceUrl'].rsplit('/', 1)[1])
data = io.BytesIO()
with zipfile.ZipFile(data, 'w') as new:
    for name in old.namelist():
        content = old.read(name)
        if name == 'meta.json':
            meta = json.loads(content)
            meta['version'] = newer
            content = json.dumps(meta).encode()
        else:
            content = pathlib.Path(sys.argv[2]).read_bytes()
        new.writestr(name, content)
(feed / 'newer.zip').write_bytes(data.getvalue())
package.update(version=newer, sourceUrl=ADDRESS.replace('manifest.json', 'newer.zip'), checksum=hashlib.md5(data.getvalue()).hexdigest())
(feed / 'manifest.json').write_text(json.dumps(manifest))

restart()  # The Update Plugins task runs at startup by itself.
wait_for('newer version fetched without being asked', lambda: any(v == newer for v, _ in queue_plugin()))
restart()
wait_for('newer version active after a restart', lambda: (newer, 'Active') in queue_plugin())
call('GET', '/Queue/Status')
print('PASS the updated plugin answers')
