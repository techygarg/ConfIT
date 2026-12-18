import Link from '@docusaurus/Link';
import CodeBlock from '@theme/CodeBlock';
import Heading from '@theme/Heading';
import mockVerification from '@example/User.ComponentTests/TestCase/15-mock-verification.yaml?raw';
import assertions from '@example/User.ComponentTests/TestCase/11-assertions.yaml?raw';
import retry from '@example/User.ComponentTests/TestCase/14-retry-and-timeout.yaml?raw';
import componentConfig from '@example/User.ComponentTests/suite.config.yaml?raw';
import integrationConfig from '@example/User.IntegrationTests/suite.config.yaml?raw';
import {excerpt} from '@site/src/lib/excerpt';
import styles from './styles.module.css';

// Every snippet below is read from the example suites CI runs, so it cannot describe a key that
// no longer exists: a marker that moves makes the build fail (src/lib/excerpt.js).
const ROWS = [
  {
    id: 'one-file',
    title: 'The same test file runs at both levels',
    text: (
      <>
        A component test starts your service in-process and answers its dependencies from mocks. An integration test
        sends the same kind of file to a deployed service. Only the suite configuration changes.
      </>
    ),
    to: '/docs/suite-setup',
    link: 'Set up a suite',
    snippets: [
      {
        title: 'component: User.ComponentTests/suite.config.yaml',
        code: excerpt(componentConfig, {file: 'component suite.config.yaml', from: 'component:', lines: 8}),
      },
      {
        title: 'integration: User.IntegrationTests/suite.config.yaml',
        code: excerpt(integrationConfig, {file: 'integration suite.config.yaml', from: 'integration:', lines: 6}),
      },
    ],
  },
  {
    id: 'mocks',
    title: 'Mocks that check how they were called',
    text: (
      <>
        A stub can answer differently on each call and count how many times your service reached it. Here a
        dependency fails once and recovers, and the test proves it was called twice.
      </>
    ),
    to: '/docs/mock-interactions',
    link: 'Mock interactions',
    snippets: [
      {
        title: '15-mock-verification.yaml',
        code: excerpt(mockVerification, {
          file: '15-mock-verification.yaml',
          after: 'CreateUser_DependencyFailsOnce:',
          from: '- request:',
          lines: 10,
        }),
      },
    ],
  },
  {
    id: 'assert',
    title: 'Assert on what changes, match what does not',
    text: (
      <>
        Ids, dates and headers are different on every run. Assert on them with a path and an operator, and let the
        rest of the body match exactly.
      </>
    ),
    to: '/docs/matchers-and-patterns',
    link: 'Matchers and patterns',
    snippets: [
      {
        title: '11-assertions.yaml',
        code: excerpt(assertions, {
          file: '11-assertions.yaml',
          after: 'CreateUser_AssertLocationAndId:',
          from: 'statusCode: 201',
          untilBlank: true,
        }),
      },
    ],
  },
  {
    id: 'retry',
    title: 'Retry work that settles later',
    text: (
      <>
        Poll an endpoint until the job is done. Each attempt is sent again and checked again, and the test fails only
        when the last attempt does.
      </>
    ),
    to: '/docs/testing-asynchronous-work',
    link: 'Testing asynchronous work',
    snippets: [
      {
        title: '14-retry-and-timeout.yaml',
        code: excerpt(retry, {file: '14-retry-and-timeout.yaml', after: 'PollJob_UntilDone:', from: 'api:', untilBlank: true}),
      },
    ],
  },
];

function Row({title, text, to, link, snippets}) {
  return (
    <div className={styles.row}>
      <div className={styles.copy}>
        <Heading as="h2" className={styles.title}>
          {title}
        </Heading>
        <p className={styles.text}>{text}</p>
        <Link className={styles.link} to={to}>
          {link}
        </Link>
      </div>
      <div className={styles.code}>
        {snippets.map((s) => (
          <CodeBlock key={s.title} language="yaml" title={s.title}>
            {s.code}
          </CodeBlock>
        ))}
      </div>
    </div>
  );
}

export default function HomepageFeatures() {
  return (
    <section className={styles.features}>
      {ROWS.map((row) => (
        <Row key={row.id} {...row} />
      ))}
      <p className={styles.examples}>
        Every snippet above comes from the example suites, which CI runs. Each capability has a test there, so they are
        the quickest way to see ConfIT in use: read{' '}
        <Link to="https://github.com/techygarg/ConfIT/tree/main/example/User.ComponentTests/TestCase">the component tests</Link>{' '}
        and{' '}
        <Link to="https://github.com/techygarg/ConfIT/tree/main/example/User.IntegrationTests/TestCase">the integration tests</Link>.
      </p>
    </section>
  );
}
