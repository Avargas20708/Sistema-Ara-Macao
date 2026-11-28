"""Crea issues una sola vez por título mediante gh; no asigna personas desconocidas."""
import csv,json,subprocess,sys
repo=sys.argv[1]
def gh(*args):return subprocess.check_output(['gh',*args],text=True)
existing={x['title'] for x in json.loads(gh('issue','list','--repo',repo,'--state','all','--limit','1000','--json','title'))}
with open('docs/trazabilidad.csv',encoding='utf-8',newline='') as f:
 for r in csv.DictReader(f):
  title=r['HU']+' '+r['Nombre']
  if title in existing:continue
  body=f"RF: {r['RF']}\nPantalla: {r['Pantalla']}\nComponente: {r['Componente']}\nPruebas: {r['Pruebas']}\n\n- [ ] Implementar\n- [ ] Probar\n- [ ] Revisar PR y evidencia"
  gh('issue','create','--repo',repo,'--title',title,'--body',body)
  existing.add(title)
