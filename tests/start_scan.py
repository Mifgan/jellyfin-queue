exec(open(__file__.replace('start_scan', 'server_check'), encoding='utf-8').read().split("try:\n    urllib")[0])
library = call('GET', '/Library/VirtualFolders')[0]
call('POST', f"/Items/{library['ItemId']}/Refresh?Recursive=true&MetadataRefreshMode=FullRefresh&ImageRefreshMode=FullRefresh&ReplaceAllMetadata=true")
print('scan started')
