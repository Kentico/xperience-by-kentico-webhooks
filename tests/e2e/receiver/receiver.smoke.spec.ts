import { expect, test } from "@playwright/test";
import {
  hookUrl,
  newSecret,
  receiver,
  uniqueEndpointName,
} from "../shared/receiver";

// The simulator's signer (/send) and verifier (/hooks) agree, without Xperience: /send posts to the
// receiver's own /hooks/{name} (loopback).

let name: string;

test.beforeEach(() => {
  name = uniqueEndpointName("smoke");
});

test.afterEach(async () => {
  await receiver.deleteEndpoint(name);
  await receiver.clearRequests(name);
});

test("a message signed with the endpoint secret verifies", async () => {
  const secret = newSecret();
  await receiver.putEndpoint(name, { secret });

  const sent = await receiver.send({
    url: hookUrl(name),
    secret,
    payload: { type: "smoke.test", data: { value: 42 } },
  });

  expect(sent.status).toBe(200);
  const [recorded] = await receiver.waitForRequests(name);
  expect(recorded.signature).toEqual({
    checked: true,
    valid: true,
    reason: "Valid",
  });
  expect(recorded.webhookId).toBe(sent.messageId);
  expect(recorded.duplicate).toBe(false);
  expect(JSON.parse(recorded.bodyText ?? "")).toEqual({
    type: "smoke.test",
    data: { value: 42 },
  });
});

test("a message signed with another secret does not verify", async () => {
  await receiver.putEndpoint(name, { secret: newSecret() });

  const sent = await receiver.send({
    url: hookUrl(name),
    secret: newSecret(),
    payload: { type: "smoke.test" },
  });

  // The receiver records and answers as configured; the check result is for the test to assert
  expect(sent.status).toBe(200);
  const [recorded] = await receiver.waitForRequests(name);
  expect(recorded.signature.valid).toBe(false);
  expect(recorded.signature.reason).toBe("No matching v1 signature");
});

test("failNext: 2 answers two 500s, then 200", async () => {
  const secret = newSecret();
  await receiver.putEndpoint(name, { secret, failNext: 2 });

  const messageId = `msg_${name}`;
  const statuses: number[] = [];
  for (let attempt = 0; attempt < 3; attempt++) {
    const sent = await receiver.send({
      url: hookUrl(name),
      secret,
      messageId,
      payload: { attempt },
    });
    statuses.push(sent.status);
  }

  expect(statuses).toEqual([500, 500, 200]);
  const recorded = await receiver.waitForRequests(
    name,
    (requests) => requests.length === 3,
  );
  expect(recorded.map((r) => r.response.status)).toEqual([500, 500, 200]);
  // Retries keep the webhook-id, so later arrivals are flagged
  expect(recorded.map((r) => r.duplicate)).toEqual([false, true, true]);
  expect((await receiver.getEndpoint(name))?.failNext).toBe(0);
});

test("the signer matches the Standard Webhooks spec test vector", async () => {
  // https://github.com/standard-webhooks/standard-webhooks (libraries' shared test vector)
  const secret = "whsec_MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw";
  await receiver.putEndpoint(name, { secret });

  await receiver.send({
    url: hookUrl(name),
    secret,
    messageId: "msg_p5jXN8AQM9LWM0D4loKWxJek",
    timestamp: 1614265330,
    rawBody: '{"test": 2432232314}',
  });

  const [recorded] = await receiver.waitForRequests(name);
  expect(recorded.headers["webhook-signature"]).toBe(
    "v1,g0hM9SsE+OTPJTGt/tmIKtSyZlE3uFJELVlNIOLJ1OE=",
  );
  // The vector's timestamp is from 2021, outside the 5-minute tolerance
  expect(recorded.signature).toEqual({
    checked: true,
    valid: false,
    reason: "Timestamp is too old",
  });
});
