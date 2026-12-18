// Lets the homepage read the real example suites (example/) as text, so the YAML it shows is
// the YAML CI runs: `import raw from '@example/User.ComponentTests/TestCase/01-user-lifecycle.yaml?raw'`.
// When an example changes shape, src/lib/excerpt.js throws and the build fails instead of the
// homepage quietly showing something that no longer exists.
const path = require('path');

module.exports = function exampleSource() {
  return {
    name: 'example-source',
    configureWebpack() {
      return {
        resolve: {alias: {'@example': path.resolve(__dirname, '../../example')}},
        module: {rules: [{resourceQuery: /raw/, type: 'asset/source'}]},
      };
    },
  };
};
