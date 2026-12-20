using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace LBUtils
{
    public static class LBUtilsMath
    {
#if KK
        public static Quaternion Normalize(Quaternion q)
        {
            float num = Mathf.Sqrt(Quaternion.Dot(q, q));
            bool flag = num < Mathf.Epsilon;
            Quaternion result;
            if (flag)
            {
                result = Quaternion.identity;
            }
            else
            {
                num = 1f / num;
                result = new Quaternion(q.x * num, q.y * num, q.z * num, q.w * num);
            }
            return result;
        }
#endif
        /// <summary>
        /// 
        /// </summary>
        /// <param name="x"></param>
        /// <param name="y"></param>
        /// <param name="z"></param>
        /// <returns></returns>
        public static Quaternion FastEuler(float x, float y, float z)
        {
            const float Deg2RadHalf = Mathf.Deg2Rad * 0.5f;

            x *= Deg2RadHalf;
            y *= Deg2RadHalf;
            z *= Deg2RadHalf;

#if KK
            return Normalize(new Quaternion(x, y, z, 1f));
#else
            return new Quaternion(x, y, z, 1f).normalized;
#endif
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="number"></param>
        /// <returns></returns>
        public static int GetPowerOfTwo(int number)
        {
            var result = 0;

            while (number > 1)
            {
                number >>= 1;
                result++;
            }
            return result;
        }
    }
}
