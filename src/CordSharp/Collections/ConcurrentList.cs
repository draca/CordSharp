using System;
using System.Collections.Generic;
using System.Linq;

namespace CordSharp.Collections
{
    public class ConcurrentList<aType>
    {
        private readonly uint MaxItems;
        private readonly object aLock = new();
        private readonly List<aType> list;

        public ConcurrentList(uint MaxItems = 0)
        {
            this.MaxItems = MaxItems;
            list = new List<aType>();
        }

        public void Add(aType aType)
        {
            lock (aLock)
            {
                if (MaxItems != 0 && list.Count >= MaxItems)
                {
                    list.RemoveAt(0);
                }

                list.Add(aType);
            }
        }

        public void Clear()
        {
            lock (aLock)
            {
                list.Clear();
            }
        }

        public void Remove(aType toRemove)
        {
            lock (aLock)
            {
                list.Remove(toRemove);
            }
        }

        public aType FirstOrDefault(Func<aType, bool> func)
        {
            lock (aLock)
            {
                return list.FirstOrDefault(func);
            }
        }

        public int RemoveAll(Predicate<aType> predicate)
        {
            lock (aLock)
            {
                return list.RemoveAll(predicate);
            }
        }

        public aType Find(Predicate<aType> predicate)
        {
            lock (aLock)
            {
                return list.Find(predicate);
            }
        }

        public bool Exist(Predicate<aType> predicate)
        {
            lock (aLock)
            {
                return list.Exists(predicate);
            }
        }

        public aType[] FindAll(Predicate<aType> predicate)
        {
            lock (aLock)
            {
                return list.FindAll(predicate).ToArray();
            }
        }

        public IOrderedEnumerable<aType> OrderBy(Func<aType, int> keySelector)
        {
            lock (aLock)
            {
                // Materialized, a lazy OrderBy would read the list after the lock is released
                return list.ToList().OrderBy(keySelector);
            }
        }

        public void AddRange(List<aType> toAdd)
        {
            if (toAdd == null)
            {
                return;
            }

            foreach (aType? add in toAdd)
            {
                Add(add);
            }
        }

        public void AddRange(aType[] toAdd)
        {
            foreach (aType? add in toAdd)
            {
                Add(add);
            }
        }

        public aType[] ToArray()
        {
            lock (aLock)
            {
                return list.ToArray();
            }
        }

        public List<aType> ToList()
        {
            lock (aLock)
            {
                return list.ToList();
            }
        }
    }
}