import CodeBlock from '@theme/CodeBlock';
import lifecycle from '@example/User.ComponentTests/TestCase/01-user-lifecycle.yaml?raw';
import {excerpt} from '@site/src/lib/excerpt';
import styles from './styles.module.css';

const FILE = '01-user-lifecycle.yaml';

// The test as it is in the example suite CI runs (the lines from `depends:` on).
const TEST = excerpt(lifecycle, {file: FILE, after: 'GetUserById:', from: 'depends:', untilBlank: true});

// What `make component` prints for that test, trimmed to the lines that matter: the response,
// what was left out of the comparison, and the xUnit result. Captured from a real run of the
// lifecycle tests (TEST_TAGS=lifecycle); keep it in step if the reporter's format changes.
const RUN = [
  {text: '▶  GetUserById', tone: 'title'},
  {text: 'Actual:   {'},
  {text: '  "id": 3,'},
  {text: '  "name": "test",'},
  {text: '  "email": "test@test.com",'},
  {text: '  "age": 10'},
  {text: '}'},
  {text: 'Ignore:   {id}'},
  {text: 'Passed ExecuteTest(testName: "GetUserById")  [38 ms]', tone: 'pass'},
];

export default function HeroSheet() {
  return (
    <figure className={styles.sheet}>
      <CodeBlock language="yaml" title={FILE}>
        {TEST}
      </CodeBlock>
      <div className={styles.run} role="img" aria-label="The console output of that test: the response, the ignored field, and a pass.">
        <div className={styles.runBar}>make component</div>
        <pre className={styles.runBody} aria-hidden="true">
          {RUN.map((line, i) => (
            <span key={i} className={`${styles.line} ${line.tone ? styles[line.tone] : ''}`} style={{'--i': i}}>
              {line.text}
              {'\n'}
            </span>
          ))}
        </pre>
      </div>
      <figcaption className={styles.caption}>
        <code>{'{{userId}}'}</code> was extracted from the response of <code>CreateUser</code>, the test before this
        one. The run output is trimmed.
      </figcaption>
    </figure>
  );
}
