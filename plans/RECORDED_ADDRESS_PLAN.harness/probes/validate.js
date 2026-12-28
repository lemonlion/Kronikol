// A report's data file against the schema written beside it, format assertions on. node validate.js <data.json> <schema.json>
const fs = require('fs');
const Ajv = require('ajv/dist/2020').default, formats = require('ajv-formats').default;
const [data, schema] = process.argv.slice(2).map(f => JSON.parse(fs.readFileSync(f, 'utf8')));
const ajv = new Ajv({ allErrors: true, strict: false });
formats(ajv);
const ok = ajv.validate(schema, data);
const errors = ajv.errors || [];
const byKind = {};
for (const e of errors) byKind[`${e.keyword} ${e.params.format || ''}`] = (byKind[`${e.keyword} ${e.params.format || ''}`] || 0) + 1;
console.log('valid:', ok, '| errors by keyword:', JSON.stringify(byKind));
const at = p => p.split('/').slice(1).reduce((o, k) => o[k.replace(/~1/g, '/')], data);
for (const v of [...new Set(errors.filter(e => e.keyword === 'format').map(e => JSON.stringify(at(e.instancePath))))]) console.log('  not a', 'uri:', v);
