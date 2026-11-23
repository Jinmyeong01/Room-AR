T = int(input())
nums = []
for _ in range(T):
    N = int(input())
    nums.append(N)

dp = [[0] * 2 for _ in range(41)]

dp[0][0] = 1
dp[0][1] = 0
dp[1][0] = 0
dp[1][1] = 1
dp[2][0] = 1
dp[2][1] = 1

for i in range(3, 41):
    dp[i][0] = dp[i-1][0] + dp[i-2][0]
    dp[i][1] = dp[i-1][1] + dp[i-2][1]

for x in nums:
    print(dp[x][0], dp[x][1])