import http from 'k6/http';
import { Counter } from 'k6/metrics';

const created = new Counter('orders_created');
const soldOut = new Counter('sold_out');
const busy = new Counter('busy_503');
http.setResponseCallback(http.expectedStatuses(201, 409));

export const options = {
    scenarios: {
        stampede: {
            executor: 'shared-iterations',
            vus: 200,          // 200 concurrent buyers
            iterations: 1000,  // 1000 total checkout attempts
            maxDuration: '60s',
        },
    },
};

const BASE = __ENV.BASE_URL || 'http://localhost:5270';
const ENDPOINT = __ENV.ENDPOINT || 'naive';
const SALE = '33333333-3333-3333-3333-333333333333';

export default function () {
    const res = http.post(
        `${BASE}/sales/${SALE}/checkout/${ENDPOINT}`,
        JSON.stringify({ quantity: 1 }),
        {
            headers: {
                'Content-Type': 'application/json',
                'X-Client-Id': `client-${__VU}-${__ITER}`,
            },
        }
    );

    if (res.status === 201) created.add(1);
    else if (res.status === 409) soldOut.add(1);
    else if (res.status === 503) busy.add(1);
}