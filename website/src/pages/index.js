import Link from '@docusaurus/Link';
import useDocusaurusContext from '@docusaurus/useDocusaurusContext';
import CodeBlock from '@theme/CodeBlock';
import Layout from '@theme/Layout';
import Heading from '@theme/Heading';
import HeroSheet from '@site/src/components/HeroSheet';
import HomepageFeatures from '@site/src/components/HomepageFeatures';
import HowItRuns from '@site/src/components/HowItRuns';
import NugetDownloads from '@site/src/components/NugetDownloads';
import CreatorNote from '@site/src/components/CreatorNote';

import styles from './index.module.css';

function HomepageHeader() {
  const {siteConfig} = useDocusaurusContext();
  return (
    <header className={styles.hero}>
      <div className={styles.heroCopy}>
        <Heading as="h1" className={styles.title}>
          {siteConfig.tagline}
        </Heading>
        <p className={styles.subtitle}>
          Define tests in YAML or JSON — no boilerplate for the common case. ConfIT sends the request, sets up and
          verifies the mocks, matches the response and asserts on it, passes values between tests, and retries work
          that settles later; you write the test definitions.
        </p>
        <div className={styles.install}>
          <CodeBlock language="bash">dotnet add package ConfIT</CodeBlock>
        </div>
        <div className={styles.buttons}>
          <Link className={styles.primaryButton} to="/docs/suite-setup">
            Get started
          </Link>
          <Link className={styles.secondaryButton} to="https://github.com/techygarg/ConfIT">
            View on GitHub
          </Link>
        </div>
        <NugetDownloads />
      </div>
      <HeroSheet />
    </header>
  );
}

export default function Home() {
  const {siteConfig} = useDocusaurusContext();
  return (
    <Layout
      title={siteConfig.tagline}
      description="ConfIT is a .NET library for declarative API integration testing -- tests are defined in JSON or YAML and executed against real or mocked HTTP services.">
      <HomepageHeader />
      <main>
        <HomepageFeatures />
        <HowItRuns />
        <CreatorNote />
      </main>
    </Layout>
  );
}
