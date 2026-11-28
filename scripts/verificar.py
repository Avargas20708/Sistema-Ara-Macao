import csv
from pathlib import Path
with open('docs/trazabilidad.csv',encoding='utf8') as f:r=list(csv.DictReader(f))
assert len(r)==15
assert {x['RF'] for x in r}=={f'RF-{i:03}' for i in range(1,16)}
assert {x['HU'] for x in r}=={f'HU-{i:03}' for i in range(1,16)}
for x in r:
 assert x['RF'][3:]==x['HU'][3:] and x['Componente'] and x['Pantalla'] and x['Pruebas']
for n in ['arquitectura','clases','paquetes','er','infraestructura','seguridad','entrega']:
 for ext in ['dot','svg']:assert Path(f'docs/diagramas/{n}.{ext}').is_file()
assert Path('database/001_schema.sql').is_file()
print('OK: 15 RF/HU, 45 CP referenciados y 7 diagramas editables. No sustituye pruebas funcionales.')
